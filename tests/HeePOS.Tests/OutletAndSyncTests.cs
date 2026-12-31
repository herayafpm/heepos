using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class OutletAndSyncTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static Product NewProduct(string name, long sell = 10_000, long cost = 4_000, long stock = 5)
    {
        var product = new Product { Barcode = Unique("B"), Name = name, SellPrice = sell, CostPrice = cost, Stock = stock };
        new ProductRepository().Save(product);
        return product;
    }

    [Fact]
    public void Gift_card_delta_operations_are_additive_idempotent_and_reject_overdraft()
    {
        var repo = new GiftCardRepository();
        var code = Unique("GD");
        var card = repo.Create(code, 10_000);
        var future = Db.Iso(DateTime.Now.AddSeconds(5));

        bool Apply(string opId, string kind, long delta, string device = "terminal-1")
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            var applied = LanSyncService.ApplyRemoteGiftCard(conn, tx, new LanGiftCardDto
            {
                SyncUuid = card.SyncUuid, Code = code, Balance = 10_000, InitialBalance = 10_000,
                Active = true, UpdatedAt = future, OperationId = opId, OperationKind = kind,
                OperationDelta = delta
            }, device);
            tx.Commit();
            return applied;
        }

        Assert.True(Apply("op-topup-1", "topup", 5_000));
        Assert.Equal(15_000, repo.GetByCode(code)!.Balance);
        // Operasi yang sama dikirim ulang tidak menambah saldo dua kali.
        Assert.True(Apply("op-topup-1", "topup", 5_000));
        Assert.Equal(15_000, repo.GetByCode(code)!.Balance);
        // Dua terminal menambah top up berbeda: keduanya diterapkan aditif, bukan snapshot saling menimpa.
        Assert.True(Apply("op-topup-2", "topup", 7_000, "terminal-2"));
        Assert.Equal(22_000, repo.GetByCode(code)!.Balance);
        // Penyesuaian negatif yang membuat saldo minus ditolak dan dicatat sebagai konflik.
        Assert.False(Apply("op-adjust-over", "adjust", -50_000));
        Assert.Equal(22_000, repo.GetByCode(code)!.Balance);
        Assert.True(Apply("op-adjust-ok", "adjust", -2_000));
        Assert.Equal(20_000, repo.GetByCode(code)!.Balance);
        Assert.True(Apply("op-refund-1", "refund", 3_000));
        Assert.Equal(23_000, repo.GetByCode(code)!.Balance);
        Assert.True(Apply("op-refund-1", "refund", 3_000));
        Assert.Equal(23_000, repo.GetByCode(code)!.Balance);
        Assert.False(Apply("op-refund-bad", "refund", -1_000));
        Assert.Equal(23_000, repo.GetByCode(code)!.Balance);
        Assert.Contains(new SyncRepository().GetConflicts(50), c => c.Entity == "gift_card" && c.EntityUuid == card.SyncUuid);
    }

    [Fact]
    public void Gift_card_mutations_enqueue_delta_payloads_in_outbox()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var sync = new SyncRepository();
        var before = sync.GetPendingOutbox(5000).Select(e => e.Seq).ToHashSet();
        try
        {
            settings.SetMany([("sync.mode", "terminal")], "uji outbox delta gift card");
            var repo = new GiftCardRepository();
            var code = Unique("GO");
            var card = repo.Create(code, 40_000);
            repo.TopUp(code, 15_000, "uji delta");
            repo.Adjust(code, -5_000, "uji delta");
            repo.SetActive(card.Id, false);
            var added = sync.GetPendingOutbox(5000).Where(e => e.Entity == "gift_card" && !before.Contains(e.Seq)).ToList();
            var operations = added.Select(e => LanSyncService.ParseGiftCardOperation(e.Payload)).OfType<LanGiftCardOperation>().ToList();
            Assert.Contains(operations, o => o.Kind == "create" && o.Delta == 40_000);
            Assert.Contains(operations, o => o.Kind == "topup" && o.Delta == 15_000);
            Assert.Contains(operations, o => o.Kind == "adjust" && o.Delta == -5_000);
            Assert.Contains(operations, o => o.Kind == "set_active");
            sync.MarkOutboxSent(added.Select(e => e.Seq));
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode)], "selesai uji outbox delta gift card");
        }
    }

    [Fact]
    public void Outlet_attribution_report_and_general_ledger_balance()
    {
        var outlets = new OutletRepository();
        var defaultOutlet = outlets.GetAll().Single(o => o.IsDefault);
        var outlet = outlets.Save(new Outlet { Code = Unique("OUT"), Name = "Cabang " + Unique("N") });
        var product = NewProduct("Produk outlet", 10_000, 4_000, 5);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            outlets.SetCurrent(outlet.Id);
            var sale = new Sale
            {
                Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000, UnitName = product.Unit }]
            };
            new SaleRepository().CreateSale(sale);
            Assert.Equal(outlet.Id, sale.OutletId);
            var repo = outlets.GetReport(DateTime.Today, DateTime.Today).Single(r => r.OutletId == outlet.Id);
            Assert.Equal(1, repo.Transactions);
            Assert.Equal(10_000, repo.NetSales);
            Assert.Equal(6_000, repo.Profit);

            var journal = new LocalDataExchangeService().ExportGeneralLedgerCsv(temp, DateTime.Today, DateTime.Today);
            Assert.True(File.Exists(journal));
            var lines = File.ReadAllLines(journal);
            Assert.StartsWith("Tanggal,Nomor,Akun,Debit,Kredit,Keterangan", lines[0]);
            long debit = 0, credit = 0;
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(',');
                debit += long.Parse(parts[3]);
                credit += long.Parse(parts[4]);
            }
            Assert.True(debit > 0);
            Assert.Equal(debit, credit);
            Assert.Contains(lines, l => l.Contains("Penjualan"));
            Assert.Contains(lines, l => l.Contains("Harga Pokok Penjualan"));
            var coded = new LocalDataExchangeService().ExportCodedJournalCsv(temp, DateTime.Today, DateTime.Today);
            Assert.True(File.Exists(coded));
            Assert.Contains("KodeAkun", File.ReadLines(coded).First());
            Assert.Contains(File.ReadLines(coded), l => l.Contains("4-1000"));
        }
        finally
        {
            outlets.SetCurrent(defaultOutlet.Id);
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Lan_host_applies_member_voucher_giftcard_and_purchase_order_from_terminal()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var product = NewProduct("Produk PO LAN", 12_000, 8_000, 5);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Master")], "uji master LAN");
            host.Start(settings, port);
            var memberUuid = Guid.NewGuid().ToString("D");
            var voucherCode = Unique("VL");
            var voucherUuid = Guid.NewGuid().ToString("D");
            var giftCode = Unique("GL");
            var giftUuid = Guid.NewGuid().ToString("D");
            var poUuid = Guid.NewGuid().ToString("D");
            var supplierName = Unique("Supplier");
            var future = Db.Iso(DateTime.Now.AddMinutes(5));
            var request = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Master",
                Members = [new LanMemberDto
                {
                    SyncUuid = memberUuid, Code = "ML" + Unique("1"), Name = "Member LAN", Phone = "0812" + Random.Shared.Next(1000000, 9999999),
                    CreditLimit = 100_000, UpdatedAt = future, IsActive = true, Points = 10
                }],
                Vouchers = [new LanVoucherDto
                {
                    SyncUuid = voucherUuid, Code = voucherCode, Name = "Voucher LAN", Kind = "nominal", Value = 2_000,
                    StartsAt = DateTime.Today.ToString("yyyy-MM-dd"), EndsAt = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"),
                    Active = true, UpdatedAt = future, UsedCount = 7
                }],
                GiftCards = [new LanGiftCardDto
                {
                    SyncUuid = giftUuid, Code = giftCode, Balance = 50_000, InitialBalance = 50_000,
                    Active = true, UpdatedAt = future
                }],
                PurchaseOrders = [new LanPurchaseOrderDto
                {
                    SyncUuid = poUuid, Number = "PO-LAN-" + Unique("1")[..8], SupplierName = supplierName, Status = "Received",
                    OrderDate = DateTime.Now, ReceivedAt = DateTime.Now, Total = 24_000, OutletCode = "PUSAT",
                    Items = [new LanPurchaseOrderItemDto
                    {
                        Barcode = product.Barcode, Name = product.Name, Qty = 3, UnitCost = 8_000,
                        ReceivedQty = 2, LineTotal = 24_000, UnitName = product.Unit, UnitFactor = 1
                    }]
                }]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(response.Ok, response.Error);
            Assert.Contains(memberUuid, response.AcceptedMemberUuids);
            Assert.Contains(voucherUuid, response.AcceptedVoucherUuids);
            Assert.Contains(giftUuid, response.AcceptedGiftCardUuids);
            Assert.Contains(poUuid, response.AcceptedPurchaseOrderUuids);
            Assert.Equal(7, new ProductRepository().GetById(product.Id)!.Stock);
            Assert.Contains(new MemberRepository().GetAll(), m => m.Name == "Member LAN");
            Assert.Equal(0, new VoucherRepository().GetByCode(voucherCode)!.UsedCount);
            Assert.Equal(50_000, new GiftCardRepository().GetByCode(giftCode)!.Balance);
            Assert.Contains(new SupplierRepository().GetAll(), s => s.Name == supplierName);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT status,received_at,outlet_id FROM purchase_orders WHERE sync_uuid=$u";
                cmd.AddParam("$u", poUuid);
                using var r = cmd.ExecuteReader();
                Assert.True(r.Read());
                Assert.Equal("Received", r.GetString(0));
                Assert.False(r.IsDBNull(1));
            }

            request.Token = response.Token;
            var duplicate = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(duplicate.Ok, duplicate.Error);
            Assert.Equal(7, new ProductRepository().GetById(product.Id)!.Stock);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM purchase_orders WHERE sync_uuid=$u";
                cmd.AddParam("$u", poUuid);
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji master LAN");
        }
    }

    [Fact]
    public void Lan_host_syncs_supplier_invoice_payment_and_records_conflict()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var hostMember = new Member { Name = "Member Host Baru", Phone = "0813" + Random.Shared.Next(1000000, 9999999) };
        new MemberRepository().Save(hostMember);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Faktur")], "uji faktur LAN");
            host.Start(settings, port);
            var invoiceUuid = Guid.NewGuid().ToString("D");
            var paymentUuid = Guid.NewGuid().ToString("D");
            var supplierName = Unique("Pemasok Faktur");
            var invoiceNumber = "BILL-LAN-" + Unique("1")[..8];
            var supplierRef = "REF-" + Unique("1");
            var request = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Faktur",
                SupplierInvoices = [new LanSupplierInvoiceDto
                {
                    SyncUuid = invoiceUuid, Number = invoiceNumber, SupplierName = supplierName,
                    SupplierReference = supplierRef, InvoiceDate = DateTime.Today, DueDate = DateTime.Today.AddDays(14),
                    Total = 100_000, Note = "Faktur uji", OutletCode = "PUSAT"
                }],
                SupplierPayments = [new LanSupplierPaymentDto
                {
                    SyncUuid = paymentUuid, InvoiceSyncUuid = invoiceUuid, InvoiceNumber = invoiceNumber,
                    Amount = 40_000, Method = "Transfer", Reference = "TRF-UJI", CreatedAt = DateTime.Now
                }],
                Members = [new LanMemberDto
                {
                    SyncUuid = "", Code = hostMember.Code, Name = "Nama Lama Dari Terminal", Phone = hostMember.Phone,
                    UpdatedAt = Db.Iso(DateTime.Now.AddMinutes(-10)), IsActive = true
                }]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(response.Ok, response.Error);
            Assert.Contains(invoiceUuid, response.AcceptedSupplierInvoiceUuids);
            Assert.Contains(paymentUuid, response.AcceptedSupplierPaymentUuids);
            Assert.Contains("versi host lebih baru", response.Error);
            Assert.Equal("Member Host Baru", new MemberRepository().GetById(hostMember.Id)!.Name);
            var conflict = new SyncRepository().GetConflicts(100).First(c => c.Entity == "member" && c.Resolution == "host_wins_newer");
            Assert.False(string.IsNullOrWhiteSpace(conflict.Payload));
            Assert.True(LanSyncService.AcceptConflictPayload(conflict));
            Assert.Equal("Nama Lama Dari Terminal", new MemberRepository().GetById(hostMember.Id)!.Name);
            Assert.DoesNotContain(new SyncRepository().GetConflicts(100), c => c.Id == conflict.Id);
            using (var conn = Db.Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM supplier_invoices WHERE sync_uuid=$u AND total=100000";
                    cmd.AddParam("$u", invoiceUuid);
                    Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM supplier_payments WHERE sync_uuid=$u AND amount=40000";
                    cmd.AddParam("$u", paymentUuid);
                    Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
            }
            request.Token = response.Token;
            var returnUuid = Guid.NewGuid().ToString("D");
            var refundUuid = Guid.NewGuid().ToString("D");
            request.SupplierReturns = [new LanSupplierReturnDto
            {
                SyncUuid = returnUuid, Number = "PR-LAN-" + Unique("1")[..8], InvoiceSyncUuid = invoiceUuid,
                InvoiceNumber = invoiceNumber, Total = 30_000, RefundAmount = 10_000, RefundMethod = "Transfer",
                Note = "Retur uji", CreatedAt = DateTime.Now
            }];
            request.SupplierRefunds = [new LanSupplierRefundDto
            {
                SyncUuid = refundUuid, InvoiceSyncUuid = invoiceUuid, InvoiceNumber = invoiceNumber,
                Amount = 5_000, Method = "Transfer", Reference = "REF-RF", CreatedAt = DateTime.Now
            }];
            request.Members = [];
            var duplicate = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(duplicate.Ok, duplicate.Error);
            Assert.Contains(returnUuid, duplicate.AcceptedSupplierReturnUuids);
            Assert.Contains(refundUuid, duplicate.AcceptedSupplierRefundUuids);
            var repeat = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(repeat.Ok, repeat.Error);
            using (var conn = Db.Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT (SELECT COUNT(*) FROM supplier_invoices WHERE sync_uuid=$i) + (SELECT COUNT(*) FROM supplier_payments WHERE sync_uuid=$p) + (SELECT COUNT(*) FROM supplier_returns WHERE sync_uuid=$r) + (SELECT COUNT(*) FROM supplier_refund_receipts WHERE sync_uuid=$f)";
                    cmd.AddParam("$i", invoiceUuid); cmd.AddParam("$p", paymentUuid);
                    cmd.AddParam("$r", returnUuid); cmd.AddParam("$f", refundUuid);
                    Assert.Equal(4L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
            }
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji faktur LAN");
        }
    }

    [Fact]
    public void Terminal_gift_card_payment_requires_host_connection_by_default()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldAddress = settings.SyncHostAddress;
        var oldRequire = settings.Get("sync.gift_card_require_online");
        var code = Unique("GG");
        var card = new GiftCardRepository().Create(code, 50_000);
        var product = NewProduct("Produk guard gift card", 50_000, 20_000, 5);
        Sale Make() => new()
        {
            Subtotal = 50_000, Total = 50_000, PaidAmount = 50_000, PaymentMethod = "Gift Card",
            GiftCardCode = code,
            Payments = [new SalePayment { Method = "Gift Card", Amount = 50_000 }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 50_000, UnitCost = 20_000, LineTotal = 50_000, UnitName = product.Unit
            }]
        };
        try
        {
            settings.SetMany([("sync.mode", "terminal"), ("sync.host_address", "127.0.0.1:1"),
                ("sync.gift_card_require_online", true)], "uji guard gift card");
            var error = Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(Make()));
            Assert.Contains("Gift Card", error.Message);
            Assert.Equal(50_000, new GiftCardRepository().GetByCode(code)!.Balance);

            settings.SetMany([("sync.gift_card_require_online", false)], "uji guard gift card nonaktif");
            var sold = new SaleRepository().CreateSale(Make());
            Assert.Equal(0, new GiftCardRepository().GetByCode(code)!.Balance);
            Assert.True(sold.Id > 0);
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode), ("sync.host_address", oldAddress),
                ("sync.gift_card_require_online", oldRequire)], "selesai uji guard gift card");
        }
    }

    [Fact]
    public void Host_applies_remote_sale_return_and_void_adjustments_idempotently()
    {
        var product = NewProduct("Produk adjustment", 10_000, 4_000, 10);
        LanSaleDto MakeSale() => new()
        {
            SyncUuid = Guid.NewGuid().ToString("D"), Number = "ADJ-" + Unique("1")[..10],
            CreatedAt = DateTime.Now, Subtotal = 20_000, Total = 20_000, PaidAmount = 20_000,
            PaymentMethod = "QRIS", CostTotal = 8_000, OperatorName = "Kasir Adjustment",
            Items =
            [
                new LanSaleItemDto
                {
                    Barcode = product.Barcode, Name = product.Name, Qty = 2, UnitPrice = 10_000,
                    UnitCost = 4_000, LineTotal = 20_000, UnitName = product.Unit, UnitFactor = 1
                }
            ],
            Payments = [new LanPaymentDto { Method = "QRIS", Amount = 20_000 }]
        };
        void ApplySale(LanSaleDto dto)
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            Assert.True(LanSyncService.ApplyRemoteSale(conn, tx, dto));
            tx.Commit();
        }
        bool ApplyAdjustment(LanSaleAdjustmentDto dto)
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            var result = LanSyncService.ApplyRemoteSaleAdjustment(conn, tx, dto);
            tx.Commit();
            return result;
        }

        var returnedSale = MakeSale();
        ApplySale(returnedSale);
        Assert.Equal(8, new ProductRepository().GetById(product.Id)!.Stock);
        var returnDto = new LanSaleAdjustmentDto
        {
            OperationId = "ret-" + Guid.NewGuid().ToString("N"), SaleSyncUuid = returnedSale.SyncUuid,
            Kind = "return", CreatedAt = DateTime.Now, RefundAmount = 10_000, Restocked = true, Note = "retur uji",
            Items = [new LanSaleAdjustmentItemDto
            {
                ItemIndex = 0, Barcode = product.Barcode, Name = product.Name, Qty = 1, UnitFactor = 1, Amount = 10_000
            }]
        };
        Assert.True(ApplyAdjustment(returnDto));
        Assert.True(ApplyAdjustment(returnDto));
        Assert.Equal(9, new ProductRepository().GetById(product.Id)!.Stock);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sale_returns r JOIN sales s ON s.id=r.sale_id WHERE s.sync_uuid=$u";
            cmd.AddParam("$u", returnedSale.SyncUuid);
            Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
        }

        var voidedSale = MakeSale();
        ApplySale(voidedSale);
        Assert.Equal(7, new ProductRepository().GetById(product.Id)!.Stock);
        var voidDto = new LanSaleAdjustmentDto
        {
            OperationId = "void-" + Guid.NewGuid().ToString("N"), SaleSyncUuid = voidedSale.SyncUuid,
            Kind = "void", CreatedAt = DateTime.Now, RefundAmount = 20_000, Note = "void uji"
        };
        Assert.True(ApplyAdjustment(voidDto));
        Assert.True(ApplyAdjustment(voidDto));
        Assert.Equal(9, new ProductRepository().GetById(product.Id)!.Stock);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT status FROM sales WHERE sync_uuid=$u";
            cmd.AddParam("$u", voidedSale.SyncUuid);
            Assert.Equal("Voided", cmd.ExecuteScalar() as string);
        }
        using (var conn = Db.Open())
        using (var tx = conn.BeginTransaction())
        {
            var unknown = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.ApplyRemoteSaleAdjustment(conn, tx, new LanSaleAdjustmentDto
                {
                    OperationId = "missing-" + Guid.NewGuid().ToString("N"),
                    SaleSyncUuid = Guid.NewGuid().ToString("D"),
                    Kind = "void", RefundAmount = 10_000
                }));
            Assert.Contains("belum tersinkron", unknown.Message);
            var voidedReturn = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.ApplyRemoteSaleAdjustment(conn, tx, new LanSaleAdjustmentDto
                {
                    OperationId = "after-void-" + Guid.NewGuid().ToString("N"),
                    SaleSyncUuid = voidedSale.SyncUuid,
                    Kind = "return", RefundAmount = 10_000
                }));
            Assert.Contains("status Voided", voidedReturn.Message);
        }
    }

    [Fact]
    public void Host_sale_return_reverses_member_benefits_and_kasbon_cumulatively()
    {
        var settings = new SettingsRepository();
        var rules = LoyaltyRules.Read(settings);
        var product = NewProduct("Produk paritas retur", 15_250, 5_000, 10);
        var member = new Member
        {
            Name = "Member Paritas " + Unique("M"),
            Phone = "08" + Random.Shared.Next(100_000_000, 999_999_999),
            Points = 100
        };
        new MemberRepository().Save(member);
        var saved = new MemberRepository().GetByCodeOrPhone(member.Phone)!;
        new MemberCreditRepository().SetCreditLimit(saved.Id, 50_000);
        var tier = MemberTierRepository.ResolveForMember(saved.Id);
        var pointsEarned = checked(rules.Earn(30_000) * tier.PointMultiplier / 10);
        const long pointsRedeemed = 5;
        var memberDiscount = rules.Discount(pointsRedeemed);
        var saleDto = new LanSaleDto
        {
            SyncUuid = Guid.NewGuid().ToString("D"), Number = "PAR-" + Unique("1")[..10],
            CreatedAt = DateTime.Now, Subtotal = 30_500, Total = 30_000,
            PaidAmount = 30_000, ChangeAmount = 0, PaymentMethod = "Campuran",
            PaymentDetail = "Tunai 10000 + Kasbon 20000", CostTotal = 10_000,
            OperatorName = "Kasir Paritas", MemberCode = saved.Code, MemberName = saved.Name,
            PointsEarned = pointsEarned, PointsRedeemed = pointsRedeemed, MemberDiscount = memberDiscount,
            Items =
            [new LanSaleItemDto
            {
                Barcode = product.Barcode, Name = product.Name, Qty = 2, UnitPrice = 15_250,
                UnitCost = 5_000, LineTotal = 30_500, UnitName = product.Unit, UnitFactor = 1
            }],
            Payments =
            [
                new LanPaymentDto { Method = "Tunai", Amount = 10_000 },
                new LanPaymentDto { Method = "Kasbon", Amount = 20_000 }
            ]
        };
        bool ApplyAdjustment(LanSaleAdjustmentDto dto)
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            var result = LanSyncService.ApplyRemoteSaleAdjustment(conn, tx, dto);
            tx.Commit();
            return result;
        }
        using (var conn = Db.Open())
        using (var tx = conn.BeginTransaction())
        {
            Assert.True(LanSyncService.ApplyRemoteSale(conn, tx, saleDto));
            tx.Commit();
        }
        var afterSale = new MemberRepository().GetById(saved.Id)!;
        Assert.Equal(100 + pointsEarned - pointsRedeemed, afterSale.Points);
        Assert.Equal(30_000, afterSale.TotalSpend);
        Assert.Equal(20_000, new MemberCreditRepository().GetBalance(saved.Id));
        Assert.Equal(8, new ProductRepository().GetById(product.Id)!.Stock);

        LanSaleAdjustmentDto ReturnDto(string prefix, long amount) => new()
        {
            OperationId = prefix + "-" + Guid.NewGuid().ToString("N"),
            SaleSyncUuid = saleDto.SyncUuid, Kind = "return", CreatedAt = DateTime.Now,
            RefundAmount = amount, Restocked = true, Note = "retur " + prefix,
            Items = [new LanSaleAdjustmentItemDto
            {
                ItemIndex = 0, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitFactor = 1, Amount = amount
            }]
        };
        var first = ReturnDto("paritas-1", 15_000);
        Assert.True(ApplyAdjustment(first));
        Assert.True(ApplyAdjustment(first));
        var partialEarned = (long)decimal.Floor((decimal)pointsEarned * 1 / 2);
        var partialRedeemed = (long)decimal.Floor((decimal)pointsRedeemed * 1 / 2);
        var afterFirst = new MemberRepository().GetById(saved.Id)!;
        Assert.Equal(100 + pointsEarned - pointsRedeemed - partialEarned + partialRedeemed, afterFirst.Points);
        Assert.Equal(15_000, afterFirst.TotalSpend);
        Assert.Equal(15_000, new MemberCreditRepository().GetBalance(saved.Id));
        Assert.Equal(9, new ProductRepository().GetById(product.Id)!.Stock);

        var second = ReturnDto("paritas-2", 15_000);
        Assert.True(ApplyAdjustment(second));
        Assert.True(ApplyAdjustment(first));
        Assert.True(ApplyAdjustment(second));
        var finalMember = new MemberRepository().GetById(saved.Id)!;
        Assert.Equal(100, finalMember.Points);
        Assert.Equal(0, finalMember.TotalSpend);
        Assert.Equal(0, new MemberCreditRepository().GetBalance(saved.Id));
        Assert.Equal(10, new ProductRepository().GetById(product.Id)!.Stock);
        using (var conn = Db.Open())
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*),COALESCE(SUM(refund_amount),0) FROM sale_returns r JOIN sales s ON s.id=r.sale_id WHERE s.sync_uuid=$u";
                cmd.AddParam("$u", saleDto.SyncUuid);
                using var r = cmd.ExecuteReader();
                Assert.True(r.Read());
                Assert.Equal(2L, r.GetInt64(0));
                Assert.Equal(30_000L, r.GetInt64(1));
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT returned_qty FROM sale_items i JOIN sales s ON s.id=i.sale_id WHERE s.sync_uuid=$u";
                cmd.AddParam("$u", saleDto.SyncUuid);
                Assert.Equal(2L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT earned_reversed,redeemed_restored,spend_reversed FROM member_sale_reversals WHERE sale_id=(SELECT id FROM sales WHERE sync_uuid=$u)";
                cmd.AddParam("$u", saleDto.SyncUuid);
                using var r = cmd.ExecuteReader();
                Assert.True(r.Read());
                Assert.Equal(pointsEarned, r.GetInt64(0));
                Assert.Equal(pointsRedeemed, r.GetInt64(1));
                Assert.Equal(30_000L, r.GetInt64(2));
            }
        }
        Assert.Contains(new MemberCreditRepository().GetEntries(saved.Id), e => e.Kind == "Retur" && e.Amount == -5_000);
        Assert.Contains(new MemberCreditRepository().GetEntries(saved.Id), e => e.Kind == "Retur" && e.Amount == -15_000);
    }

    [Fact]
    public void Terminal_void_and_return_enqueue_sale_adjustment_operations()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var product = NewProduct("Produk adjustment outbox", 10_000, 4_000, 5);
        var sales = new SaleRepository();
        var sync = new SyncRepository();
        Sale Make() => new()
        {
            Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000, PaymentMethod = "QRIS",
            Payments = [new SalePayment { Method = "QRIS", Amount = 10_000 }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000, UnitName = product.Unit
            }]
        };
        try
        {
            settings.SetMany([("sync.mode", "terminal")], "uji outbox adjustment");
            var before = sync.GetPendingOutbox(5000).Select(e => e.Seq).ToHashSet();
            var voided = sales.CreateSale(Make());
            sales.VoidSale(voided.Id, "uji void sinkron");
            var added = sync.GetPendingOutbox(5000)
                .Where(e => e.Entity == "sale_adjustment" && !before.Contains(e.Seq)).ToList();
            Assert.Single(added);
            Assert.Contains("\"Kind\":\"void\"", added[0].Payload);
            sync.MarkOutboxSent(added.Select(e => e.Seq));

            var beforeReturn = sync.GetPendingOutbox(5000).Select(e => e.Seq).ToHashSet();
            var returned = sales.CreateSale(Make());
            var ret = sales.CreateReturn(returned.Id, new Dictionary<long, long> { [returned.Items[0].Id] = 1 }, true, "uji retur sinkron");
            var retAdded = sync.GetPendingOutbox(5000)
                .Where(e => e.Entity == "sale_adjustment" && !beforeReturn.Contains(e.Seq)).ToList();
            Assert.Single(retAdded);
            Assert.Contains("\"Kind\":\"return\"", retAdded[0].Payload);
            Assert.Contains("\"RefundAmount\":10000", retAdded[0].Payload);
            sync.MarkOutboxSent(retAdded.Select(e => e.Seq));
            Assert.Single(ret.Items);
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode)], "selesai uji outbox adjustment");
        }
    }

    [Fact]
    public void Host_gift_card_reservation_prevents_double_spend_and_is_consumed_by_sync_sale()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var product = NewProduct("Produk reservasi gift card", 10_000, 4_000, 10);
        var code = Unique("GR");
        new GiftCardRepository().Create(code, 50_000);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Reservasi")], "uji reservasi gift card");
            host.Start(settings, port);
            var deviceId = Guid.NewGuid().ToString("D");
            var reservationId = Guid.NewGuid().ToString("N");
            var reserve = new LanRequest
            {
                Type = "gift_card_reserve", DeviceId = deviceId, DeviceName = "Terminal Reservasi",
                ReservationId = reservationId, GiftCardCode = code, GiftCardAmount = 20_000
            };
            var reserved = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, reserve);
            Assert.True(reserved.Ok, reserved.Error);
            Assert.Equal(30_000, reserved.GiftCardBalance);
            Assert.Equal(30_000, new GiftCardRepository().GetByCode(code)!.Balance);

            var duplicate = new LanRequest
            {
                Type = "gift_card_reserve", DeviceId = deviceId, DeviceName = "Terminal Reservasi",
                Token = reserved.Token,
                ReservationId = reservationId, GiftCardCode = code, GiftCardAmount = 20_000
            };
            var duplicated = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, duplicate);
            Assert.True(duplicated.Ok, duplicated.Error);
            Assert.Equal(30_000, new GiftCardRepository().GetByCode(code)!.Balance);

            var sale = new LanSaleDto
            {
                SyncUuid = Guid.NewGuid().ToString("D"), Number = "INV-RES-" + Unique("1")[..8],
                CreatedAt = DateTime.Now, Subtotal = 20_000, Total = 20_000, PaidAmount = 20_000,
                PaymentMethod = "Gift Card", GiftCardCode = code, GiftCardAmount = 20_000,
                GiftCardReservationId = reservationId, CostTotal = 8_000, OperatorName = "Kasir Reservasi",
                Items = [new LanSaleItemDto
                {
                    Barcode = product.Barcode, Name = product.Name, Qty = 2, UnitPrice = 10_000,
                    UnitCost = 4_000, LineTotal = 20_000, UnitName = product.Unit, UnitFactor = 1
                }],
                Payments = [new LanPaymentDto { Method = "Gift Card", Amount = 20_000 }]
            };
            var sync = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, new LanRequest
            {
                Type = "sync", DeviceId = deviceId, DeviceName = "Terminal Reservasi",
                Token = reserved.Token, Sales = [sale]
            });
            Assert.True(sync.Ok, sync.Error);
            Assert.Contains(sale.SyncUuid, sync.AcceptedSaleUuids);
            Assert.Equal(30_000, new GiftCardRepository().GetByCode(code)!.Balance);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM gift_card_transactions WHERE note='Pembayaran penjualan (reservasi)' AND amount=-20000";
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
            using (var conn = Db.Open())
            using (var tx = conn.BeginTransaction())
            {
                Assert.False(GiftCardRepository.ReleaseReservation(conn, tx, reservationId, "dibatalkan", Db.Iso(DateTime.Now)));
                tx.Commit();
            }
            Assert.Equal(30_000, new GiftCardRepository().GetByCode(code)!.Balance);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji reservasi gift card");
        }
    }

    [Fact]
    public void Reserve_gift_card_client_holds_balance_and_persists_session_token()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldHostPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var oldAddress = settings.SyncHostAddress;
        var oldRequire = settings.Get("sync.gift_card_require_online");
        var oldDeviceId = settings.Get("sync.device_id");
        var oldToken = settings.SyncToken;
        var code = Unique("GC");
        new GiftCardRepository().Create(code, 50_000);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Klien Reservasi")], "uji klien reservasi");
            host.Start(settings, port);
            settings.SetMany([("sync.mode", "terminal"), ("sync.host_address", $"127.0.0.1:{port}"),
                ("sync.gift_card_require_online", true),
                ("sync.device_id", Guid.NewGuid().ToString("D")), ("sync.token", "")], "uji klien reservasi");
            var reservationId = LanSyncService.ReserveGiftCardForPayment(code, 12_000, settings);
            Assert.False(string.IsNullOrWhiteSpace(reservationId));
            Assert.Equal(32, reservationId!.Length);
            Assert.Equal(38_000, new GiftCardRepository().GetByCode(code)!.Balance);
            Assert.False(string.IsNullOrWhiteSpace(settings.SyncToken));

            var rejected = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.ReserveGiftCardForPayment(code, 50_000, settings));
            Assert.Contains("ditolak host", rejected.Message);
            Assert.Equal(38_000, new GiftCardRepository().GetByCode(code)!.Balance);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldHostPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName),
                ("sync.host_address", oldAddress), ("sync.gift_card_require_online", oldRequire),
                ("sync.device_id", oldDeviceId), ("sync.token", oldToken)], "selesai uji klien reservasi");
        }
    }

    [Fact]
    public void Failed_gift_card_checkout_releases_hold_and_explicit_release_is_idempotent()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldHostPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var oldAddress = settings.SyncHostAddress;
        var oldRequire = settings.Get("sync.gift_card_require_online");
        var oldDeviceId = settings.Get("sync.device_id");
        var oldToken = settings.SyncToken;
        var code = Unique("GH");
        new GiftCardRepository().Create(code, 50_000);
        var product = NewProduct("Produk release reservasi", 10_000, 4_000, 5);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Release Reservasi")], "uji release reservasi");
            host.Start(settings, port);
            settings.SetMany([("sync.mode", "terminal"), ("sync.host_address", $"127.0.0.1:{port}"),
                ("sync.gift_card_require_online", true),
                ("sync.device_id", Guid.NewGuid().ToString("D")), ("sync.token", "")], "uji release reservasi");
            var invalid = new Sale
            {
                Subtotal = 10_000, Total = 9_900, Rounding = 100, PaidAmount = 9_900,
                PaymentMethod = "Gift Card", GiftCardCode = code,
                Payments = [new SalePayment { Method = "Gift Card", Amount = 9_900 }],
                Items = [new SaleItem
                {
                    ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000, UnitName = product.Unit
                }]
            };
            var error = Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(invalid));
            Assert.Contains("Pembulatan", error.Message);
            Assert.Equal(50_000, new GiftCardRepository().GetByCode(code)!.Balance);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id WHERE c.code=$c AND t.note LIKE 'reservasi:%'";
                cmd.AddParam("$c", code);
                Assert.Equal(0L, Convert.ToInt64(cmd.ExecuteScalar()));
                cmd.CommandText = "SELECT COUNT(*) FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id WHERE c.code=$c AND t.note LIKE 'dibatalkan:reservasi:%'";
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }

            // Muat ulang cache token sesi yang disimpan oleh reservasi internal CreateSale.
            _ = settings.GetSnapshot(refresh: true);
            var reservationId = LanSyncService.ReserveGiftCardForPayment(code, 12_000, settings);
            Assert.NotNull(reservationId);
            Assert.Equal(38_000, new GiftCardRepository().GetByCode(code)!.Balance);
            Assert.True(LanSyncService.ReleaseGiftCardReservation(reservationId, settings));
            Assert.Equal(50_000, new GiftCardRepository().GetByCode(code)!.Balance);
            Assert.True(LanSyncService.ReleaseGiftCardReservation(reservationId, settings));
            Assert.Equal(50_000, new GiftCardRepository().GetByCode(code)!.Balance);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldHostPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName),
                ("sync.host_address", oldAddress), ("sync.gift_card_require_online", oldRequire),
                ("sync.device_id", oldDeviceId), ("sync.token", oldToken)], "selesai uji release reservasi");
        }
    }

    [Fact]
    public void Reservation_rejects_mismatch_and_falls_back_to_redeem_after_expiry()
    {
        var product = NewProduct("Produk fallback reservasi", 10_000, 4_000, 5);
        var code = Unique("GF");
        new GiftCardRepository().Create(code, 25_000);
        var sale = new SaleRepository().CreateSale(new Sale
        {
            Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000, PaymentMethod = "QRIS",
            Payments = [new SalePayment { Method = "QRIS", Amount = 10_000 }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000, UnitName = product.Unit
            }]
        });
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var reservationId = "res-" + Guid.NewGuid().ToString("N");
        var now = Db.Iso(DateTime.Now);
        var old = Db.Iso(DateTime.Now.AddMinutes(-30));
        Assert.Equal(15_000, GiftCardRepository.Reserve(conn, tx, code, 10_000, reservationId, old));
        Assert.Throws<InvalidOperationException>(() =>
            GiftCardRepository.Reserve(conn, tx, code, 5_000, reservationId, now));
        Assert.Throws<InvalidOperationException>(() =>
            GiftCardRepository.ConsumeReservation(conn, tx, code, 5_000, reservationId, sale.Id));
        Assert.Equal(1, GiftCardRepository.ReleaseExpiredReservations(conn, tx,
            Db.Iso(DateTime.Now.AddMinutes(-15)), now));
        Assert.Equal(15_000, GiftCardRepository.ConsumeReservation(conn, tx, code, 10_000, reservationId, sale.Id));
        tx.Commit();
        Assert.Equal(15_000, new GiftCardRepository().GetByCode(code)!.Balance);
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id WHERE c.code=$c AND t.note='Pembayaran penjualan' AND t.sale_id=$sale";
        check.AddParam("$c", code); check.AddParam("$sale", sale.Id);
        Assert.Equal(1L, Convert.ToInt64(check.ExecuteScalar()));
    }

    [Fact]
    public void Expired_gift_card_reservation_is_released()
    {
        var code = Unique("GE");
        new GiftCardRepository().Create(code, 25_000);
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var old = Db.Iso(DateTime.Now.AddMinutes(-30));
        Assert.Equal(15_000, GiftCardRepository.Reserve(conn, tx, code, 10_000, "expired-" + Guid.NewGuid().ToString("N"), old));
        Assert.Equal(1, GiftCardRepository.ReleaseExpiredReservations(conn, tx,
            Db.Iso(DateTime.Now.AddMinutes(-15)), Db.Iso(DateTime.Now)));
        Assert.Equal(0, GiftCardRepository.ReleaseExpiredReservations(conn, tx,
            Db.Iso(DateTime.Now.AddMinutes(-15)), Db.Iso(DateTime.Now)));
        tx.Commit();
        Assert.Equal(25_000, new GiftCardRepository().GetByCode(code)!.Balance);
    }

    [Fact]
    public void Host_requires_per_outlet_secret_when_configured()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var oldSecrets = settings.SyncOutletSecrets;
        var defaultCode = new OutletRepository().GetAll().Single(o => o.IsDefault).Code.ToUpperInvariant();
        var secret = LanSyncService.GenerateOutletSecret();
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Rahasia Outlet"),
                ("sync.outlet_secrets", LanSyncService.ParseOutletSecretsEditor(defaultCode + "=" + secret))],
                "uji rahasia outlet");
            host.Start(settings, port);
            var deviceId = Guid.NewGuid().ToString("D");
            var request = new LanRequest
            {
                Type = "sync", DeviceId = deviceId, DeviceName = "Terminal Rahasia", OutletCode = defaultCode
            };
            var missing = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.False(missing.Ok);
            Assert.Contains("Rahasia outlet tidak cocok", missing.Error);

            request.RequestId = Guid.NewGuid().ToString("N");
            request.OutletSecret = "RAHASIA-SALAH-123";
            var wrongError = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request));
            Assert.Contains("Host menolak", wrongError.Message);

            request.RequestId = Guid.NewGuid().ToString("N");
            request.OutletSecret = secret;
            var accepted = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(accepted.Ok, accepted.Error);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName),
                ("sync.outlet_secrets", oldSecrets)], "selesai uji rahasia outlet");
        }
    }

    [Fact]
    public void Host_multi_outlet_routes_sync_to_separate_outlet_database()
    {
        var outlets = new OutletRepository();
        var branch = outlets.Save(new Outlet { Code = Unique("CB"), Name = "Cabang DB " + Unique("N") });
        var product = NewProduct("Produk multi outlet", 15_000, 6_000, 5);
        var path = OutletDatabaseService.CreateOutletDatabase(branch);
        Assert.True(File.Exists(path));
        var registered = outlets.GetById(branch.Id)!;
        Assert.True(registered.HasSeparateDatabase);
        var branchProductBefore = 0L;
        using (Db.UseOutletDatabase(path))
        {
            Assert.Contains(new ProductRepository().GetAll(), p => p.Barcode == product.Barcode);
            branchProductBefore = new ProductRepository().GetById(product.Id)!.Stock;
        }
        Assert.Equal(5, branchProductBefore);
        Assert.Equal(5, new ProductRepository().GetById(product.Id)!.Stock);

        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Multi Outlet")], "uji host multi outlet");
            host.Start(settings, port);
            var saleUuid = Guid.NewGuid().ToString("D");
            var request = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Cabang",
                OutletCode = branch.Code,
                Sales = [new LanSaleDto
                {
                    SyncUuid = saleUuid, Number = "INV-OUTLET-" + Unique("1")[..8], CreatedAt = DateTime.Now,
                    Subtotal = 15_000, Total = 15_000, PaidAmount = 15_000, PaymentMethod = "QRIS",
                    OutletCode = branch.Code, OperatorName = "Kasir Cabang",
                    Items = [new LanSaleItemDto
                    {
                        Barcode = product.Barcode, Name = product.Name, Qty = 1, UnitPrice = 15_000,
                        UnitCost = 6_000, LineTotal = 15_000, UnitName = product.Unit, UnitFactor = 1
                    }],
                    Payments = [new LanPaymentDto { Method = "QRIS", Amount = 15_000 }]
                }]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(response.Ok, response.Error);
            Assert.Contains(saleUuid, response.AcceptedSaleUuids);
            Assert.Equal(5, new ProductRepository().GetById(product.Id)!.Stock);
            using (var primary = Db.Open())
            using (var cmd = primary.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
                cmd.AddParam("$u", saleUuid);
                Assert.Equal(0L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
            using (Db.UseOutletDatabase(path))
            {
                Assert.Equal(4, new ProductRepository().GetById(product.Id)!.Stock);
                using var conn = Db.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
                cmd.AddParam("$u", saleUuid);
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
            var unknown = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), OutletCode = "TIDAKADA" });
            Assert.False(unknown.Ok);
            Assert.Contains("tidak terdaftar", unknown.Error);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji host multi outlet");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lan_and_dashboard_support_tls(bool dashboard)
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
        var oldDashboardToken = settings.DashboardToken;
        var oldTls = dashboard ? settings.DashboardTls : settings.SyncTls;
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldName = settings.SyncDeviceName;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var code = Unique("TLS");
        try
        {
            if (dashboard)
            {
                settings.SetMany([("sync.pair_code", code), ("dashboard.tls", true), ("store.name", "Toko TLS")], "uji TLS dasbor");
                using var server = new LanDashboardServer();
                server.Start(settings, port);
                Assert.True(server.IsTls);
                var token = LanSyncService.EnsureDashboardToken(settings);
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                using var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
                ssl.AuthenticateAsClient("HeePOS LAN");
                var req = Encoding.ASCII.GetBytes($"GET /?code={token} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                ssl.Write(req);
                using var reader = new StreamReader(ssl, Encoding.UTF8);
                var reply = reader.ReadToEnd();
                Assert.Contains("200 OK", reply);
                Assert.Contains("Toko TLS", reply);
                Assert.Contains("Strict-Transport-Security:", reply);
                server.Stop();
            }
            else
            {
                settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port), ("sync.pair_code", code),
                    ("sync.device_name", "Host TLS"), ("sync.tls", true)], "uji TLS LAN");
                using var host = new LanHostServer();
                host.Start(settings, port);
                Assert.True(host.IsTls);
                Assert.False(string.IsNullOrWhiteSpace(host.CertificateFingerprint));
                string? learned = null;
                var response = LanSyncService.SendRequest($"127.0.0.1:{port}", code,
                    new LanRequest { Type = "ping", DeviceName = "Uji TLS" }, useTls: true, learnFingerprint: fp => learned = fp);
                Assert.True(response.Ok);
                Assert.Equal(host.CertificateFingerprint, learned);
                var pinned = LanSyncService.SendRequest($"127.0.0.1:{port}", code,
                    new LanRequest { Type = "ping", DeviceName = "Uji TLS" }, useTls: true, pinnedFingerprint: learned);
                Assert.True(pinned.Ok);
                Assert.Throws<InvalidOperationException>(() => LanSyncService.SendRequest($"127.0.0.1:{port}", code,
                    new LanRequest { Type = "ping", DeviceName = "Uji TLS" }, useTls: true, pinnedFingerprint: "deadbeef"));
                host.Stop();
            }
        }
        finally
        {
            if (dashboard) settings.SetMany([("dashboard.tls", oldTls), ("sync.pair_code", oldCode), ("dashboard.token", oldDashboardToken)], "selesai TLS dasbor");
            else settings.SetMany([("sync.tls", oldTls), ("sync.pair_code", oldCode), ("sync.mode", oldMode),
                ("sync.host_port", (long)oldPort), ("sync.device_name", oldName)], "selesai TLS LAN");
        }
    }
}
