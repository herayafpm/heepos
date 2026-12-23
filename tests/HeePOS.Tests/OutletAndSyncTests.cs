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
            Assert.Contains(new SyncRepository().GetConflicts(100), c => c.Entity == "member" && c.Resolution == "host_wins_newer");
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
            var duplicate = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(duplicate.Ok, duplicate.Error);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT (SELECT COUNT(*) FROM supplier_invoices WHERE sync_uuid=$i) + (SELECT COUNT(*) FROM supplier_payments WHERE sync_uuid=$p)";
                cmd.AddParam("$i", invoiceUuid); cmd.AddParam("$p", paymentUuid);
                Assert.Equal(2L, Convert.ToInt64(cmd.ExecuteScalar()));
            }
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji faktur LAN");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lan_and_dashboard_support_tls(bool dashboard)
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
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
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                using var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
                ssl.AuthenticateAsClient("HeePOS LAN");
                var req = Encoding.ASCII.GetBytes($"GET /?code={code} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                ssl.Write(req);
                using var reader = new StreamReader(ssl, Encoding.UTF8);
                var reply = reader.ReadToEnd();
                Assert.Contains("200 OK", reply);
                Assert.Contains("Toko TLS", reply);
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
            if (dashboard) settings.SetMany([("dashboard.tls", oldTls), ("sync.pair_code", oldCode)], "selesai TLS dasbor");
            else settings.SetMany([("sync.tls", oldTls), ("sync.pair_code", oldCode), ("sync.mode", oldMode),
                ("sync.host_port", (long)oldPort), ("sync.device_name", oldName)], "selesai TLS LAN");
        }
    }
}
