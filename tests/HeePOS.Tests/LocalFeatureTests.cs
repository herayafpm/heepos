using System.IO;
using System.Net;
using System.Net.Sockets;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class LocalFeatureTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static Product NewProduct(string name, long sell = 100_000, long cost = 50_000, long stock = 10)
    {
        var product = new Product { Barcode = Unique("BRC"), Name = name, SellPrice = sell, CostPrice = cost, Stock = stock };
        new ProductRepository().Save(product);
        return product;
    }

    [Fact]
    public void Voucher_gift_card_and_tier_are_applied_and_recorded()
    {
        var product = NewProduct("Produk promo");
        var voucherCode = Unique("VOUCHER");
        var voucher = new Voucher
        {
            Code = voucherCode, Name = "Diskon 10%", Kind = "percent", Value = 10,
            MinPurchase = 50_000, MaxDiscount = 15_000, UsageLimit = 2, EndsAt = DateTime.Today.AddDays(5)
        };
        new VoucherRepository().Save(voucher);
        Assert.Equal(10_000, new VoucherRepository().Quote(voucherCode, 100_000, null)!.Discount);
        Assert.Equal(15_000, new VoucherRepository().Quote(voucherCode, 200_000, null)!.Discount);
        Assert.Throws<InvalidOperationException>(() => new VoucherRepository().Quote(voucherCode, 40_000, null));

        var cardCode = Unique("GC");
        var card = new GiftCardRepository().Create(cardCode, 100_000);
        Assert.Equal(100_000, card.Balance);

        var sale = new Sale
        {
            Subtotal = 100_000, TransactionDiscount = 0, MemberDiscount = 0, TierDiscount = 0,
            VoucherCode = voucherCode, VoucherDiscount = 10_000, Total = 90_000,
            PaidAmount = 90_000, PaymentMethod = "Gift Card", GiftCardCode = cardCode,
            Payments = [new SalePayment { Method = "Gift Card", Amount = 90_000, Detail = "Gift Card " + cardCode }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = 1, UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000, UnitName = product.Unit
            }]
        };
        var created = new SaleRepository().CreateSale(sale);
        Assert.Equal(10_000, created.VoucherDiscount);
        Assert.Equal(90_000, created.GiftCardAmount);
        Assert.Equal(1, new VoucherRepository().GetByCode(voucherCode)!.UsedCount);
        Assert.Equal(10_000, new GiftCardRepository().GetByCode(cardCode)!.Balance);
        Assert.Equal(9, new ProductRepository().GetById(product.Id)!.Stock);

        // Kuota voucher dihormati dan saldo gift card tidak dapat negatif.
        new VoucherRepository().Quote(voucherCode, 100_000, null);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE vouchers SET used_count=2 WHERE code=$c";
            cmd.AddParam("$c", voucherCode);
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidOperationException>(() => new VoucherRepository().Quote(voucherCode, 100_000, null));
        Assert.Throws<InvalidOperationException>(() => new GiftCardRepository().TopUp(cardCode, 0));

        var member = new Member { Name = "Member Gold", TotalSpend = 5_000_000 };
        new MemberRepository().Save(member);
        var tier = MemberTierRepository.ResolveForMember(member.Id);
        Assert.Equal("Gold", tier.Name);
        Assert.Equal(5, tier.DiscountPercent);

        var tierSale = new Sale
        {
            Subtotal = 100_000, MemberId = member.Id, MemberName = member.Name, TierDiscount = 5_000,
            Total = 95_000, PaidAmount = 95_000, PaymentMethod = "QRIS",
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = 1, UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000, UnitName = product.Unit
            }]
        };
        var tierCreated = new SaleRepository().CreateSale(tierSale);
        Assert.Equal(5_000, tierCreated.TierDiscount);
        Assert.Equal(95_000, tierCreated.Total);
    }

    [Fact]
    public void Gift_card_redeem_rejects_insufficient_balance_and_tracks_transactions()
    {
        var card = new GiftCardRepository().Create(Unique("GC"), 25_000);
        var product = NewProduct("Produk kartu", 50_000, 20_000);
        var sale = new Sale
        {
            Subtotal = 50_000, Total = 50_000, PaidAmount = 50_000, PaymentMethod = "Gift Card",
            GiftCardCode = card.Code,
            Payments = [new SalePayment { Method = "Gift Card", Amount = 50_000 }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 50_000, UnitCost = 20_000, LineTotal = 50_000, UnitName = product.Unit
            }]
        };
        Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(sale));
        Assert.Equal(25_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        Assert.Equal(10, new ProductRepository().GetById(product.Id)!.Stock);
        new GiftCardRepository().TopUp(card.Code, 30_000, "Top up uji");
        Assert.Equal(55_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        Assert.Contains(new GiftCardRepository().GetTransactions(card.Id), t => t.Kind == "topup" && t.Amount == 30_000);
    }

    [Fact]
    public void Gift_card_balance_is_refunded_on_void_and_return()
    {
        var product = NewProduct("Produk refund kartu", 100_000, 40_000, stock: 5);
        var card = new GiftCardRepository().Create(Unique("GC"), 300_000);
        Sale Make(int qty) => new()
        {
            Subtotal = 100_000L * qty, Total = 100_000L * qty, PaidAmount = 100_000L * qty,
            PaymentMethod = "Gift Card", GiftCardCode = card.Code,
            Payments = [new SalePayment { Method = "Gift Card", Amount = 100_000L * qty }],
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = qty, UnitPrice = 100_000, UnitCost = 40_000, LineTotal = 100_000L * qty,
                UnitName = product.Unit
            }]
        };
        var sales = new SaleRepository();
        var sold = sales.CreateSale(Make(1));
        Assert.Equal(200_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        sales.VoidSale(sold.Id, "uji void");
        Assert.Equal(300_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        Assert.Equal(5, new ProductRepository().GetById(product.Id)!.Stock);

        var second = sales.CreateSale(Make(2));
        Assert.Equal(100_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        var ret = sales.CreateReturn(second.Id, new Dictionary<long, long> { [second.Items[0].Id] = 1 }, true, "uji retur");
        Assert.Equal(100_000, ret.RefundAmount);
        Assert.Equal(200_000, new GiftCardRepository().GetByCode(card.Code)!.Balance);
        Assert.Equal(4, new ProductRepository().GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Stock_transfer_moves_quantity_between_locations_atomically()
    {
        var repo = new StockLocationRepository();
        var code = Unique("GD");
        var warehouse = repo.SaveLocation(new StockLocation { Code = code, Name = "Gudang " + code });
        var main = repo.GetLocations().Single(l => l.IsDefault);
        var product = NewProduct("Produk transfer", stock: 10);

        var transfer = repo.Transfer(product.Id, main.Id, warehouse.Id, 4, "kirim gudang");
        Assert.Equal(6, new ProductRepository().GetById(product.Id)!.Stock);
        Assert.Equal(4, repo.GetProductStock(product.Id).Single(s => s.LocationId == warehouse.Id).Stock);
        Assert.StartsWith("TRF-", transfer.Number);

        repo.Transfer(product.Id, warehouse.Id, main.Id, 2, "kembali");
        Assert.Equal(8, new ProductRepository().GetById(product.Id)!.Stock);
        Assert.Equal(2, repo.GetProductStock(product.Id).Single(s => s.LocationId == warehouse.Id).Stock);
        Assert.Throws<InvalidOperationException>(() => repo.Transfer(product.Id, warehouse.Id, main.Id, 3, "kurang"));
        Assert.Equal(2, repo.GetTransfers(10, product.Id).Count);

        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT stock FROM product_stock WHERE product_id=$p AND location_id=$l";
        cmd.AddParam("$p", product.Id); cmd.AddParam("$l", main.Id);
        Assert.Equal(8L, Convert.ToInt64(cmd.ExecuteScalar()));
    }

    [Fact]
    public void Supplier_prices_are_mapped_and_preferred_supplier_sorts_first()
    {
        var product = NewProduct("Produk pemasok");
        var suppliers = new SupplierRepository();
        var cheap = new Supplier { Name = Unique("Pemasok Murah") };
        var fast = new Supplier { Name = Unique("Pemasok Cepat") };
        suppliers.Save(cheap); suppliers.Save(fast);
        var repo = new SupplierProductRepository();
        repo.Save(product.Id, cheap.Id, "SKU-A", 7_000, 5, false, "murah");
        repo.Save(product.Id, fast.Id, "SKU-B", 7_500, 1, true, "utama");
        var rows = repo.GetForProduct(product.Id);
        Assert.Equal(2, rows.Count);
        Assert.Equal(fast.Id, rows[0].SupplierId);
        Assert.True(rows[0].Preferred);
        Assert.Equal(7_500, rows[0].EffectiveCost);
        repo.Save(product.Id, fast.Id, "SKU-B2", 7_200, 1, true, "harga baru");
        Assert.Equal(7_200, repo.GetForProduct(product.Id).First(r => r.SupplierId == fast.Id).LastCost);
        repo.Remove(product.Id, cheap.Id);
        Assert.Single(repo.GetForProduct(product.Id));
    }

    [Fact]
    public void Expiry_markdown_creates_price_rule_for_expiring_batch()
    {
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = Unique("EXP"), Name = "Produk kedaluwarsa",
            SellPrice = 20_000, CostPrice = 10_000, Stock = 0, TrackExpiry = true
        };
        products.Save(product);
        products.StockIn(product.Id, 5, 10_000, "Pemasok", DateTime.Today.AddDays(1), "batch uji");
        var service = new ExpiryMarkdownService();
        var alert = service.GetAlerts(10).SingleOrDefault(a => a.ProductId == product.Id);
        Assert.NotNull(alert);
        Assert.Equal(25, alert!.DiscountPercent);
        Assert.Equal(15_000, alert.SuggestedPrice);
        var applied = service.ApplyDue();
        Assert.True(applied >= 1);
        var price = RetailPricing.Price(product.Id, null, 1, false, 20_000);
        Assert.Equal(15_000, price);
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM price_rules WHERE source_key=$k AND active=1";
        cmd.AddParam("$k", "expiry:" + alert.BatchId);
        Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
    }

    [Fact]
    public void Blind_cash_count_handover_and_operator_summary_work()
    {
        var cash = new CashDrawerRepository();
        var existing = cash.GetOpenShift();
        if (existing is not null) cash.Close(existing.Id, 0, "bersihkan uji");
        var service = new CashCountService();
        var shift = cash.Open(100_000, "Kasir A", "uji hitung");
        cash.AddMovement(shift.Id, "in", 50_000, "tambah kas");
        var counts = new Dictionary<long, long> { [100_000] = 1, [50_000] = 1 };
        var closed = service.CloseBlind(shift.Id, counts, "hitung buta");
        Assert.Equal(150_000, closed.ClosingCash);
        Assert.Equal(150_000, closed.ExpectedCash);
        Assert.Equal(0, closed.Difference);
        Assert.False(string.IsNullOrWhiteSpace(closed.ClosedBy));
        var saved = service.GetCounts(shift.Id).Single();
        Assert.True(saved.Blind);
        Assert.Equal(150_000, saved.Total);

        var second = cash.Open(200_000, "Kasir A", "serah terima");
        var next = service.Handover(second.Id, "Kasir B", new Dictionary<long, long> { [100_000] = 2 }, "ganti shift");
        Assert.Equal("Kasir B", next.OpenedBy);
        Assert.Equal(200_000, next.OpeningCash);
        var old = cash.GetShift(second.Id)!;
        Assert.Equal("Closed", old.Status);
        Assert.Equal("Kasir A", old.HandoverFrom);
        Assert.Equal("Kasir B", old.HandoverTo);
        Assert.Contains(service.GetCounts(second.Id), c => c.Kind == "handover");
        var summary = service.GetOperatorDiscrepancies(DateTime.Today, DateTime.Today);
        Assert.Contains(summary, s => s.OperatorName == "Kasir B" || s.OperatorName == "Kasir A");
        if (cash.GetOpenShift() is { } open) cash.Close(open.Id, 200_000, "selesai uji");
    }

    [Fact]
    public void Digital_receipt_builds_links_and_text()
    {
        var sale = new Sale
        {
            Number = "INV-TEST-1", CreatedAt = DateTime.Today, Subtotal = 20_000, Total = 18_000,
            VoucherCode = "HEMAT10", VoucherDiscount = 2_000, PaidAmount = 18_000, PaymentMethod = "QRIS",
            Payments = [new SalePayment { Method = "QRIS", Amount = 18_000 }],
            Items = [new SaleItem { Name = "Kopi", Qty = 1, UnitPrice = 20_000, LineTotal = 20_000 }]
        };
        var text = DigitalReceiptService.ReceiptText(sale);
        Assert.Contains("INV-TEST-1", text);
        Assert.Contains("Voucher HEMAT10", text);
        Assert.Equal("628123456789", DigitalReceiptService.NormalizePhone("08123456789"));
        var wa = DigitalReceiptService.WhatsAppUrl("08123456789", sale, pdfPath: "C:\\temp\\struk.pdf");
        Assert.StartsWith("https://wa.me/628123456789?text=", wa);
        Assert.Contains("PDF%20struk", wa);
        var mail = DigitalReceiptService.MailtoUrl("pelanggan@example.com", sale);
        Assert.StartsWith("mailto:", mail);
        Assert.Throws<InvalidOperationException>(() => DigitalReceiptService.WhatsAppUrl("123", sale));
        Assert.Throws<InvalidOperationException>(() => DigitalReceiptService.MailtoUrl("bukan-email", sale));
    }

    [Fact]
    public void Local_excel_import_and_accounting_csv_export_work()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-local-excel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new LocalDataExchangeService();
            var membersPath = Path.Combine(temp, "members.xlsx");
            LocalDataExchangeService.WriteMemberTemplate(membersPath);
            var memberName = "Member Impor " + Guid.NewGuid().ToString("N")[..6];
            using (var wb = new ClosedXML.Excel.XLWorkbook(membersPath))
            {
                var s = wb.Worksheet(1);
                s.Cell(2, 1).Value = "";
                s.Cell(2, 2).Value = memberName;
                s.Cell(2, 3).Value = "0813" + Random.Shared.Next(1000000, 9999999);
                s.Cell(2, 7).Value = 250000;
                wb.Save();
            }
            var members = service.ImportMembers(membersPath);
            Assert.Equal(1, members.Added);
            Assert.Contains(new MemberRepository().GetAll(), m => m.Name == memberName && m.CreditLimit == 250_000);

            var suppliersPath = Path.Combine(temp, "suppliers.xlsx");
            LocalDataExchangeService.WriteSupplierTemplate(suppliersPath);
            var supplierName = "Pemasok Impor " + Guid.NewGuid().ToString("N")[..6];
            using (var wb = new ClosedXML.Excel.XLWorkbook(suppliersPath))
            {
                wb.Worksheet(1).Cell(2, 1).Value = supplierName;
                wb.Save();
            }
            var suppliers = service.ImportSuppliers(suppliersPath);
            Assert.Equal(1, suppliers.Added);
            Assert.Contains(new SupplierRepository().GetAll(), s => s.Name == supplierName);

            var product = NewProduct("Produk satuan impor");
            var unitsPath = Path.Combine(temp, "units.xlsx");
            LocalDataExchangeService.WriteUnitTemplate(unitsPath);
            using (var wb = new ClosedXML.Excel.XLWorkbook(unitsPath))
            {
                var s = wb.Worksheet(1);
                s.Cell(2, 1).Value = product.Barcode;
                s.Cell(2, 2).Value = "dus";
                s.Cell(2, 3).Value = "DUS-" + Guid.NewGuid().ToString("N")[..6];
                s.Cell(2, 4).Value = 12;
                s.Cell(2, 5).Value = 1_200_000;
                s.Cell(2, 6).Value = "Ya";
                wb.Save();
            }
            var units = service.ImportUnits(unitsPath);
            Assert.Equal(1, units.Added);
            Assert.Contains(new ProductUnitRepository().GetAll(product.Id), u => u.Name == "dus" && u.Factor == 12);

            var exportFolder = Path.Combine(temp, "csv");
            var files = service.ExportAccountingCsv(exportFolder, DateTime.Today.AddDays(-1), DateTime.Today);
            Assert.Equal(5, files.Count);
            Assert.All(files, f => Assert.True(File.Exists(f)));
            Assert.Contains("Nomor,Tanggal", File.ReadAllText(files[0]));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Coded_journal_export_keeps_multiline_fields_in_one_safe_record()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new LocalDataExchangeService();
            var before = ReadCsvRecords(File.ReadAllText(service.ExportCodedJournalCsv(temp, DateTime.Today, DateTime.Today)));
            var category = "Umum\n1,2,3,=1+1,=2+2,foo-" + Unique("J");
            new BusinessReportRepository().AddExpense(category, 12_345, "Transfer", Unique("REF"), "Uji sel aman");

            var coded = service.ExportCodedJournalCsv(temp, DateTime.Today, DateTime.Today);
            var records = ReadCsvRecords(File.ReadAllText(coded));
            Assert.Equal(before.Count + 2, records.Count);
            Assert.All(records.Skip(1), r => Assert.Equal(7, r.Count));
            Assert.DoesNotContain(records.Skip(1), r => r.Any(cell => cell.StartsWith("=")));
            var debitRecord = Assert.Single(records.Skip(1), r =>
                r.Count >= 7 && r[6] == "Biaya operasional" && r[3].Contains(category));
            var expenseRecords = records.Where(r => r.Count >= 2 && r[1] == debitRecord[1]).ToList();
            Assert.Equal(2, expenseRecords.Count);
            Assert.Contains(expenseRecords, r => r[4] == "12345" && r[5] == "0");
            Assert.Contains(expenseRecords, r => r[4] == "0" && r[5] == "12345");

            var ledger = service.ExportGeneralLedgerCsv(temp, DateTime.Today, DateTime.Today);
            var ledgerRecords = ReadCsvRecords(File.ReadAllText(ledger));
            Assert.All(ledgerRecords.Skip(1), r => Assert.Equal(6, r.Count));
            Assert.Contains(ledgerRecords, r => r[2] == "Biaya - " + category && r[5] == "Biaya operasional");
            Assert.Contains(ledgerRecords, r => r[1] == debitRecord[1] && r[2] == "Bank Transfer" && r[4] == "12345");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Excel_import_minimal_columns_preserves_existing_optional_fields_and_status()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-import-preserve-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new LocalDataExchangeService();
            var tag = Unique("IMP");
            string MakeWorkbook(string name, string[] headers, object?[] row)
            {
                var path = Path.Combine(temp, name);
                using var wb = new ClosedXML.Excel.XLWorkbook();
                var sheet = wb.Worksheets.Add("Data");
                for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
                for (var c = 0; c < row.Length; c++)
                    if (row[c] is { } value) sheet.Cell(2, c + 1).Value = ClosedXML.Excel.XLCellValue.FromObject(value);
                wb.SaveAs(path);
                return path;
            }

            var memberPhone = "08" + Random.Shared.NextInt64(100_000_000, 999_999_999);
            var members = new MemberRepository();
            members.Save(new Member
            {
                Name = "Member Lama " + tag, Phone = memberPhone,
                Email = "lama@example.com", Address = "Alamat Lama", Note = "Catatan Lama"
            });
            var member = members.GetByCodeOrPhone(memberPhone)!;
            new MemberCreditRepository().SetCreditLimit(member.Id, 250_000);
            var memberImport = service.ImportMembers(MakeWorkbook("members.xlsx",
                ["Kode", "Nama"], [member.Code, "Member Baru " + tag]));
            Assert.Equal(1, memberImport.Updated);
            member = members.GetById(member.Id)!;
            Assert.Equal("Member Baru " + tag, member.Name);
            Assert.Equal(memberPhone, member.Phone);
            Assert.Equal("lama@example.com", member.Email);
            Assert.Equal("Alamat Lama", member.Address);
            Assert.Equal("Catatan Lama", member.Note);
            Assert.Equal(250_000, member.CreditLimit);

            var suppliers = new SupplierRepository();
            suppliers.Save(new Supplier
            {
                Name = "Pemasok Lama " + tag, Phone = "0215551234", Address = "Alamat Pemasok", Note = "Catatan Pemasok"
            });
            var supplier = suppliers.GetAll(includeInactive: true).Single(s => s.Name == "Pemasok Lama " + tag);
            var supplierImport = service.ImportSuppliers(MakeWorkbook("suppliers.xlsx",
                ["Nama", "Telepon", "Alamat", "Catatan"], ["Pemasok Lama " + tag, "", "", ""]));
            Assert.Equal(1, supplierImport.Updated);
            supplier = suppliers.GetById(supplier.Id)!;
            Assert.Equal("0215551234", supplier.Phone);
            Assert.Equal("Alamat Pemasok", supplier.Address);
            Assert.Equal("Catatan Pemasok", supplier.Note);

            var product = NewProduct("Produk satuan impor " + tag);
            var units = new ProductUnitRepository();
            units.Save(new ProductUnit
            {
                ProductId = product.Id, Name = "dus", Barcode = "DUS-LAMA",
                Factor = 12, SellPrice = 120_000, IsActive = false
            });
            var unit = units.GetAll(product.Id, includeInactive: true).Single(u => u.Name == "dus");
            var unitMissing = service.ImportUnits(MakeWorkbook("units-missing.xlsx",
                ["BarcodeProduk", "NamaSatuan", "Isi", "HargaJual"], [product.Barcode, "dus", 24, 240_000]));
            Assert.Equal(1, unitMissing.Updated);
            unit = units.Get(unit.Id)!;
            Assert.Equal(24, unit.Factor);
            Assert.Equal("DUS-LAMA", unit.Barcode);
            Assert.False(unit.IsActive);
            var unitBlank = service.ImportUnits(MakeWorkbook("units-blank.xlsx",
                ["BarcodeProduk", "NamaSatuan", "BarcodeSatuan", "Isi", "HargaJual", "Aktif"],
                [product.Barcode, "dus", "", 36, 360_000, ""]));
            Assert.Equal(1, unitBlank.Updated);
            unit = units.Get(unit.Id)!;
            Assert.Equal(36, unit.Factor);
            Assert.Equal("DUS-LAMA", unit.Barcode);
            Assert.False(unit.IsActive);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    private static List<List<string>> ReadCsvRecords(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { record.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record.Add(cell.ToString()); cell.Clear();
                if (record.Count > 1 || record[0].Length > 0) records.Add(record);
                record = new List<string>();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || record.Count > 0)
        {
            record.Add(cell.ToString());
            records.Add(record);
        }
        return records;
    }

    [Fact]
    public void Sync_package_is_encrypted_and_import_is_idempotent()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-syncpkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var path = Path.Combine(temp, "data.heeposync");
            var service = new SyncPackageService();
            var before = service.Export(path);
            Assert.True(File.Exists(path));
            Assert.True(BackupCrypto.IsEncrypted(path));
            Assert.True(before.Products >= 1);
            var productsBefore = new ProductRepository().GetAll(includeInactive: true).Count;
            var imported = service.Import(path);
            Assert.Equal(before.Products, imported.Products);
            Assert.Equal(productsBefore, new ProductRepository().GetAll(includeInactive: true).Count);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Backup_copies_to_multiple_destinations_with_hash_verification()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-multibackup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var settings = new SettingsRepository();
        var originalFolder = settings.BackupFolder;
        var originalDest = settings.Get(BackupDestinationsService.SettingKey);
        try
        {
            var backupFolder = Path.Combine(temp, "backup");
            var usb = Path.Combine(temp, "usb");
            Directory.CreateDirectory(backupFolder); Directory.CreateDirectory(usb);
            settings.SetMany([("backup.folder", backupFolder)]);
            var backup = new BackupService(settings).BackupNow();
            Assert.True(backup.Success, backup.Message);
            settings.Set(BackupDestinationsService.SettingKey,
                System.Text.Json.JsonSerializer.Serialize(new[] { usb, Path.Combine(temp, "tidak-ada") }));
            var results = BackupDestinationsService.CopyLatestToAll(settings);
            Assert.Equal(2, results.Count);
            Assert.True(results.Single(r => r.Folder == usb).Success);
            Assert.False(results.Single(r => r.Folder.EndsWith("tidak-ada")).Success);
            var latest = OffsiteBackup.FindLatest(backupFolder)!;
            Assert.Equal(UpdateService.ComputeSha256(latest),
                UpdateService.ComputeSha256(Path.Combine(usb, Path.GetFileName(latest))));
        }
        finally
        {
            settings.SetMany([("backup.folder", originalFolder)]);
            settings.Set(BackupDestinationsService.SettingKey, originalDest);
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Lan_host_pairs_accepts_sale_idempotently_and_serves_catalog()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var product = NewProduct("Produk LAN", sell: 12_000, cost: 7_000, stock: 5);
        int port;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Uji")], "uji LAN");
            host.Start(settings, port);
            var deviceId = Guid.NewGuid().ToString("D");
            var saleUuid = Guid.NewGuid().ToString("D");
            var request = new LanRequest
            {
                Type = "sync", DeviceId = deviceId, DeviceName = "Terminal Uji",
                Sales =
                [
                    new LanSaleDto
                    {
                        SyncUuid = saleUuid, Number = "INV-LAN-" + Guid.NewGuid().ToString("N")[..6],
                        CreatedAt = DateTime.Now, Subtotal = 12_000, Total = 12_000, PaidAmount = 12_000,
                        PaymentMethod = "QRIS", PaymentDetail = "QRIS (dikonfirmasi manual)",
                        CostTotal = 7_000, OperatorName = "Kasir LAN",
                        Items = [new LanSaleItemDto
                        {
                            Barcode = product.Barcode, Name = product.Name, Qty = 1,
                            UnitPrice = 12_000, UnitCost = 7_000, LineTotal = 12_000,
                            UnitName = product.Unit, UnitFactor = 1
                        }],
                        Payments = [new LanPaymentDto { Method = "QRIS", Amount = 12_000 }]
                    }
                ]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(response.Ok, response.Error);
            Assert.False(string.IsNullOrWhiteSpace(response.Token));
            Assert.Contains(saleUuid, response.AcceptedSaleUuids);
            Assert.Contains(response.Catalog!.Products, p => p.Barcode == product.Barcode);
            Assert.Equal(4, new ProductRepository().GetById(product.Id)!.Stock);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
                cmd.AddParam("$u", saleUuid);
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }

            // Token yang sama harus diterima; pengiriman ulang idempoten tidak menambah stok berkurang dua kali.
            request.Token = response.Token;
            var duplicate = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(duplicate.Ok, duplicate.Error);
            Assert.Equal(4, new ProductRepository().GetById(product.Id)!.Stock);
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
                cmd.AddParam("$u", saleUuid);
                Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            }

            var ping = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "ping", DeviceName = "Uji" });
            Assert.True(ping.Ok);
            Assert.Equal("Host Uji", ping.HostName);

            var wrongToken = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "sync", DeviceId = deviceId, DeviceName = "Penyusup", Token = "salah" });
            Assert.False(wrongToken.Ok);
            Assert.Throws<InvalidOperationException>(() => LanSyncService.SendRequest($"127.0.0.1:{port}", "KODESALAH",
                new LanRequest { Type = "ping", DeviceName = "Uji" }));
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji LAN");
        }
    }

    [Fact]
    public void Terminal_sale_enters_outbox_and_change_log_tracks_changes()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var product = NewProduct("Produk outbox", sell: 5_000, cost: 2_000, stock: 3);
        try
        {
            settings.SetMany([("sync.mode", "terminal")], "uji outbox");
            var sale = new Sale
            {
                Subtotal = 5_000, Total = 5_000, PaidAmount = 5_000, PaymentMethod = "QRIS",
                Items = [new SaleItem
                {
                    ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000, UnitName = product.Unit
                }]
            };
            new SaleRepository().CreateSale(sale);
            var pending = new SyncRepository().GetPendingOutbox(100);
            Assert.Contains(pending, p => p.Entity == "sale" && p.EntityUuid == sale.SyncUuid);
            var changes = new SyncRepository().GetChangesSince(0, 500);
            Assert.Contains(changes, c => c.Entity == "sale" && c.EntityUuid == sale.SyncUuid);
            Assert.Contains(changes, c => c.Entity == "product" && c.EntityUuid.Length > 0);
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode)], "selesai uji outbox");
        }
    }
}
