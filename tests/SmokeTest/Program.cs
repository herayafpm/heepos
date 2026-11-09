using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace SmokeTest;

internal static class Program
{
    private static int _failures;

    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("id-ID");

        if (args.Length >= 2 && args[0] == "--seed")
        {
            Environment.SetEnvironmentVariable("HEEPOS_DATA", args[1]);
            Db.Initialize();
            SeedDemoData();
            return 0;
        }

        if (args.Length >= 1 && args[0] == "--perf")
        {
            var productCount = args.Length >= 2 && int.TryParse(args[1], out var products) ? products : 10_000;
            var saleCount = args.Length >= 3 && int.TryParse(args[2], out var sales) ? sales : 50_000;
            var perfDir = Path.Combine(Path.GetTempPath(), "heepos-perf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(perfDir);
            Environment.SetEnvironmentVariable("HEEPOS_DATA", perfDir);
            return PerfTest.Run(perfDir, productCount, saleCount);
        }

        var temp = Path.Combine(Path.GetTempPath(), "heepos-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        Environment.SetEnvironmentVariable("HEEPOS_DATA", temp);

        try
        {
            Db.Initialize();
            Check("Versi skema database", Db.GetSchemaVersion() == Db.CurrentSchemaVersion,
                Db.GetSchemaVersion().ToString());
            TestDateFormat();
            var settings = new SettingsRepository();
            settings.StoreName = "Toko Uji";
            settings.BackupFolder = Path.Combine(temp, "backup");
            settings.BackupQuotaGb = 1;

            TestTotp();
            TestQris();
            TestProductsAndSales(settings);
            TestExcel(temp);
            TestExcelEdgeCases(temp);
            TestSupplierAndPurchaseOrder();
            TestStockOpname();
            TestSplitPaymentMemberAndCash();
            TestAuth(settings);
            TestSupportToken(settings);
            TestBackup(settings);
            TestReceipt(settings);
            TestRestore(settings);
            TestBackupScheduler(settings);
            TestAuditLogs(settings);
            TestBackupRetention(settings);
            TestPinLockout(settings);
            TestIntegrity();
            TestReportExport(temp, settings);
            TestUpdateService(temp, settings);
            TestChangelog();
            TestAppLog();
            TestReceiptAdvanced(settings, temp);
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine("FATAL: " + ex);
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "SEMUA TES LULUS" : $"{_failures} TES GAGAL");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestDateFormat()
    {
        var date = new DateTime(2026, 11, 6, 15, 33, 26);
        var iso = Db.Iso(date);
        Check("Format tanggal DB stabil", iso == "2026-11-06 15:33:26", iso);
        Check("Parse tanggal DB", Db.ParseDate(iso) == date, Db.ParseDate(iso).ToString("O"));
        Check("Parse tanggal lama (titik)", Db.ParseDate("2026-11-06 15.33.26") == date,
            Db.ParseDate("2026-11-06 15.33.26").ToString("O"));
    }

    private static void TestTotp()
    {
        var secret = TotpService.Base32Encode(Encoding.ASCII.GetBytes("12345678901234567890"));
        Check("TOTP base32", secret == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        var code = TotpService.ComputeCode("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", 1);
        Check("TOTP RFC 6238 step 1", code == "287082", code);
    }

    private static void TestQris()
    {
        static string Tlv(string id, string value) => id + value.Length.ToString("00") + value;

        var body = "000201" + "010211"
                   + Tlv("26", "0012ID.CO.TEST123")
                   + Tlv("52", "5999")
                   + Tlv("53", "360")
                   + Tlv("58", "ID")
                   + Tlv("59", "Toko Uji")
                   + Tlv("60", "Jakarta")
                   + "6304";
        var payload = body + QrisService.ComputeCrc16(body);

        var validation = QrisService.Validate(payload);
        Check("QRIS valid", validation.IsValid, validation.Message);
        Check("QRIS merchant", validation.MerchantName == "Toko Uji", validation.MerchantName);
        Check("QRIS statis terdeteksi", !validation.IsDynamic, "terdeteksi dinamis");

        var modified = QrisService.BuildWithAmount(payload, 50_000);
        Check("QRIS nominal dibuat", modified is not null, "null");
        if (modified is not null)
        {
            Check("QRIS tag nominal", modified.Contains("540550000"), modified);
            Check("QRIS jadi dinamis", modified.Contains("010212"), modified);
            var modifiedValidation = QrisService.Validate(modified);
            Check("QRIS hasil valid", modifiedValidation.IsValid, modifiedValidation.Message);
            Check("QRIS dinamis terdeteksi", modifiedValidation.IsDynamic, "tidak terdeteksi");
            Check("QRIS nominal terbaca", modifiedValidation.Amount == 50_000,
                modifiedValidation.Amount?.ToString() ?? "null");

            var png = QrisService.GeneratePng(modified, 8);
            var image = new BitmapImage();
            using (var stream = new MemoryStream(png))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }
            var decoded = QrisService.DecodeBitmap(image);
            Check("QRIS decode gambar", decoded == modified, decoded ?? "null");
        }
    }

    private static void TestProductsAndSales(SettingsRepository settings)
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var reports = new ReportRepository();

        var product = new Product
        {
            Barcode = "8991234567890",
            Name = "Kopi Uji",
            Category = "Minuman",
            Unit = "pcs",
            CostPrice = 3000,
            SellPrice = 4000,
            Stock = 20,
            MinStock = 5
        };
        products.Save(product);
        Check("Produk tersimpan", product.Id > 0, product.Id.ToString());
        Check("Kategori produk tersimpan", products.GetCategories().Contains("Minuman"),
            string.Join(",", products.GetCategories()));

        products.AddCategory("Kategori Uji");
        Check("Kategori baru ditambahkan", products.GetCategories().Contains("Kategori Uji"),
            string.Join(",", products.GetCategories()));
        products.RenameCategory("Minuman", "Minuman Dingin");
        Check("Kategori diubah", products.GetById(product.Id)!.Category == "Minuman Dingin",
            products.GetById(product.Id)!.Category);
        products.RenameCategory("Minuman Dingin", "Minuman");
        products.DeleteCategory("Kategori Uji");
        Check("Kategori dihapus", !products.GetCategories().Contains("Kategori Uji"),
            string.Join(",", products.GetCategories()));

        products.StockIn(product.Id, 10, 3500, "Pemasok Uji", DateTime.Today.AddMonths(6), "Stok masuk uji");
        var afterIn = products.GetById(product.Id)!;
        Check("Stok masuk", afterIn.Stock == 30, afterIn.Stock.ToString());
        Check("Biaya rata-rata", afterIn.CostPrice == 3167, afterIn.CostPrice.ToString());
        Check("Batch kedaluwarsa", products.GetBatches(product.Id).Count == 1,
            products.GetBatches(product.Id).Count.ToString());

        var sale = new Sale
        {
            Subtotal = 8000,
            ItemDiscountTotal = 0,
            TransactionDiscount = 0,
            TaxRate = 0,
            TaxIncluded = true,
            TaxAmount = 0,
            Total = 8000,
            PaidAmount = 10000,
            ChangeAmount = 2000,
            PaymentMethod = "Tunai",
            PaymentDetail = "Tunai",
            Items =
            {
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 2,
                    UnitPrice = 4000,
                    UnitCost = afterIn.CostPrice,
                    DiscountAmount = 0,
                    LineTotal = 8000
                }
            }
        };
        sales.CreateSale(sale);
        Check("Nomor transaksi", sale.Number.StartsWith("INV-"), sale.Number);
        Check("Stok berkurang", products.GetById(product.Id)!.Stock == 28,
            products.GetById(product.Id)!.Stock.ToString());

        var loaded = sales.GetSale(sale.Id);
        Check("Detail transaksi", loaded is { Items.Count: 1 }, loaded?.Items.Count.ToString() ?? "null");

        var ret = sales.CreateReturn(sale.Id, new Dictionary<long, long> { [loaded!.Items[0].Id] = 1 },
            true, "Retur uji");
        Check("Retur tercatat", ret.RefundAmount == 4000, ret.RefundAmount.ToString());
        Check("Stok retur", products.GetById(product.Id)!.Stock == 29,
            products.GetById(product.Id)!.Stock.ToString());

        var sale2 = new Sale
        {
            Subtotal = 4000,
            Total = 4000,
            PaidAmount = 4000,
            PaymentMethod = "QRIS",
            PaymentDetail = "QRIS",
            Items =
            {
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 1,
                    UnitPrice = 4000,
                    UnitCost = afterIn.CostPrice,
                    LineTotal = 4000
                }
            }
        };
        sales.CreateSale(sale2);
        sales.VoidSale(sale2.Id, "Uji batal");
        Check("Void mengembalikan stok", products.GetById(product.Id)!.Stock == 29,
            products.GetById(product.Id)!.Stock.ToString());
        Check("Void status", sales.GetSale(sale2.Id)!.Status == "Voided",
            sales.GetSale(sale2.Id)!.Status);

        var summary = reports.GetSummary(DateTime.Today, DateTime.Today);
        Check("Laporan transaksi", summary.Transactions == 1, summary.Transactions.ToString());
        Check("Laporan penjualan", summary.NetSales == 8000, summary.NetSales.ToString());
        Check("Laporan retur", summary.Refunds == 4000, summary.Refunds.ToString());
        Check("Laporan laba", summary.Profit == 8000 - 2 * 3167,
            summary.Profit.ToString());

        var movements = products.GetMovements(100);
        Check("Riwayat pergerakan", movements.Count >= 5, movements.Count.ToString());
    }

    private static void TestExcel(string temp)
    {
        var path = Path.Combine(temp, "template.xlsx");
        ExcelService.WriteTemplate(path);
        Check("Template Excel dibuat", File.Exists(path), path);

        var excel = new ExcelService(new ProductRepository());
        var result = excel.Import(path);
        Check("Impor Excel", result.Added == 1, $"added={result.Added}, err={string.Join(";", result.Errors)}");
        var imported = new ProductRepository().GetByBarcode("8991002101234");
        Check("Produk hasil impor", imported is not null, "null");
    }

    private static void TestExcelEdgeCases(string temp)
    {
        static XLWorkbook NewWorkbook(params string[] headers)
        {
            var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("Produk");
            for (var i = 0; i < headers.Length; i++)
                sheet.Cell(1, i + 1).Value = headers[i];
            return workbook;
        }

        var duplicatePath = Path.Combine(temp, "impor-ganda.xlsx");
        using (var workbook = NewWorkbook("Barcode", "Nama", "HargaJual"))
        {
            var sheet = workbook.Worksheet(1);
            sheet.Cell(2, 1).Value = "DUP-001";
            sheet.Cell(2, 2).Value = "Barang Ganda 1";
            sheet.Cell(2, 3).Value = 1000;
            sheet.Cell(3, 1).Value = "DUP-001";
            sheet.Cell(3, 2).Value = "Barang Ganda 2";
            sheet.Cell(3, 3).Value = 2000;
            workbook.SaveAs(duplicatePath);
        }

        var duplicates = new ExcelService(new ProductRepository()).Import(duplicatePath);
        Check("Impor barcode ganda menolak baris kedua",
            duplicates.Added == 1 && duplicates.Skipped == 1 &&
            duplicates.Errors.Any(e => e.Contains("ganda")),
            $"added={duplicates.Added} skipped={duplicates.Skipped}");

        var missingPath = Path.Combine(temp, "impor-kolom-kurang.xlsx");
        using (var workbook = NewWorkbook("Barcode", "Nama"))
        {
            workbook.Worksheet(1).Cell(2, 1).Value = "KURANG-001";
            workbook.Worksheet(1).Cell(2, 2).Value = "Tanpa Harga";
            workbook.SaveAs(missingPath);
        }

        var missingRejected = false;
        try { new ExcelService(new ProductRepository()).Import(missingPath); }
        catch (InvalidOperationException ex) { missingRejected = ex.Message.Contains("wajib"); }
        Check("Impor tanpa kolom wajib ditolak", missingRejected, "tidak ditolak");

        var products = new ProductRepository();
        var inactive = new Product
        {
            Barcode = "EDGE-INACTIVE",
            Name = "Produk Nonaktif",
            Unit = "pcs",
            CostPrice = 1000,
            SellPrice = 1500,
            Stock = 10
        };
        products.Save(inactive);
        products.SetActive(inactive.Id, false);

        var inactivePath = Path.Combine(temp, "impor-nonaktif.xlsx");
        using (var workbook = NewWorkbook("Barcode", "Nama", "HargaJual", "Stok"))
        {
            var sheet = workbook.Worksheet(1);
            sheet.Cell(2, 1).Value = "EDGE-INACTIVE";
            sheet.Cell(2, 2).Value = "Produk Nonaktif Diubah";
            sheet.Cell(2, 3).Value = 2500;
            sheet.Cell(2, 4).Value = 99;
            workbook.SaveAs(inactivePath);
        }

        var inactiveResult = new ExcelService(products).Import(inactivePath);
        var after = products.GetByBarcode("EDGE-INACTIVE", includeInactive: true);
        Check("Impor memperbarui produk nonaktif tanpa mengubah stok/status",
            inactiveResult.Updated == 1 && after is not null &&
            after.Name == "Produk Nonaktif Diubah" && after.SellPrice == 2500 &&
            after.Stock == 10 && !after.IsActive,
            $"updated={inactiveResult.Updated} name={after?.Name} stok={after?.Stock} aktif={after?.IsActive}");

        var thousandsPath = Path.Combine(temp, "impor-ribuan.xlsx");
        using (var workbook = NewWorkbook("Barcode", "Nama", "HargaJual"))
        {
            var sheet = workbook.Worksheet(1);
            sheet.Cell(2, 1).Value = "EDGE-RIBU";
            sheet.Cell(2, 2).Value = "Harga Pemisah Ribuan";
            sheet.Cell(2, 3).Value = "4.500";
            workbook.SaveAs(thousandsPath);
        }

        var thousands = new ExcelService(products).Import(thousandsPath);
        var priced = products.GetByBarcode("EDGE-RIBU");
        Check("Impor harga dengan pemisah ribuan",
            thousands.Added == 1 && priced?.SellPrice == 4500,
            $"added={thousands.Added} harga={priced?.SellPrice}");
    }

    private static void TestSupplierAndPurchaseOrder()
    {
        var supplierRepo = new SupplierRepository();
        var supplier = new Supplier { Name = "PT Pemasok Uji", Phone = "081234567890" };
        supplierRepo.Save(supplier);
        Check("Pemasok tersimpan", supplier.Id > 0, supplier.Id.ToString());
        Check("Pemasok dapat dicari", supplierRepo.Search("Pemasok Uji").Count == 1,
            supplierRepo.Search("Pemasok Uji").Count.ToString());

        var duplicateRejected = false;
        try { supplierRepo.Save(new Supplier { Name = "PT Pemasok Uji" }); }
        catch (InvalidOperationException) { duplicateRejected = true; }
        Check("Nama pemasok duplikat ditolak", duplicateRejected, "duplikat diterima");

        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "PO-ITEM-1",
            Name = "Produk PO",
            Unit = "pcs",
            CostPrice = 1000,
            SellPrice = 1500,
            Stock = 5
        };
        products.Save(product);

        var poRepo = new PurchaseOrderRepository();
        var po = new PurchaseOrder
        {
            SupplierId = supplier.Id,
            OrderDate = DateTime.Today,
            Items =
            {
                new PurchaseOrderItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 10,
                    UnitCost = 1200
                }
            }
        };
        poRepo.Save(po);
        Check("Nomor PO dibuat", po.Number.StartsWith("PO-"), po.Number);
        Check("Total PO benar", po.Total == 12000, po.Total.ToString());

        poRepo.Receive(po.Id);
        var received = poRepo.GetById(po.Id)!;
        var after = products.GetById(product.Id)!;
        Check("PO diterima", received.Status == "Received", received.Status);
        Check("Stok PO bertambah", after.Stock == 15, after.Stock.ToString());
        Check("Harga rata-rata PO", after.CostPrice == 1133, after.CostPrice.ToString());

        var doubleReceiveRejected = false;
        try { poRepo.Receive(po.Id); }
        catch (InvalidOperationException) { doubleReceiveRejected = true; }
        Check("PO tidak bisa diterima dua kali", doubleReceiveRejected, "diterima dua kali");
    }

    private static void TestStockOpname()
    {
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "OPNAME-ITEM-1",
            Name = "Produk Opname",
            Unit = "pcs",
            CostPrice = 1000,
            SellPrice = 2000,
            Stock = 20
        };
        products.Save(product);

        var repo = new StockOpnameRepository();
        var id = repo.Commit(new Dictionary<long, long> { [product.Id] = 17 }, "Hitung fisik uji");
        var opname = repo.GetById(id)!;
        Check("Stok opname tercatat", opname.Number.StartsWith("SO-"), opname.Number);
        Check("Selisih opname", opname.TotalDifference == -3, opname.TotalDifference.ToString());
        Check("Stok opname diterapkan", products.GetById(product.Id)!.Stock == 17,
            products.GetById(product.Id)!.Stock.ToString());
        Check("Riwayat opname", repo.GetAll().Any(o => o.Id == id), "tidak ada");

        var negativeRejected = false;
        try { repo.Commit(new Dictionary<long, long> { [product.Id] = -1 }, "Negatif"); }
        catch (InvalidOperationException) { negativeRejected = true; }
        Check("Stok fisik negatif ditolak", negativeRejected, "negatif diterima");
    }

    private static void TestSplitPaymentMemberAndCash()
    {
        var members = new MemberRepository();
        var member = new Member { Name = "Member Uji", Phone = "081200000001" };
        members.Save(member);
        Check("Member tersimpan dengan kode", member.Code.StartsWith("M"), member.Code);
        Check("Member dapat dicari", members.Search("Member Uji").Count == 1, "tidak ditemukan");

        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "SPLIT-ITEM-1",
            Name = "Produk Split",
            Unit = "pcs",
            CostPrice = 4000,
            SellPrice = 6000,
            Stock = 10
        };
        products.Save(product);

        var cash = new CashDrawerRepository();
        var shift = cash.Open(100_000, "Pemilik", "Uji shift");
        Check("Shift kas dibuka", shift.IsOpen, shift.Status);
        var secondOpenRejected = false;
        try { cash.Open(50_000, "Pemilik", ""); }
        catch (InvalidOperationException) { secondOpenRejected = true; }
        Check("Shift ganda ditolak", secondOpenRejected, "shift ganda diterima");

        var sales = new SaleRepository();
        var sale = new Sale
        {
            Subtotal = 12_000,
            Total = 12_000,
            PaidAmount = 12_000,
            MemberId = member.Id,
            MemberName = member.Name,
            PointsEarned = 1,
            ShiftId = shift.Id,
            Items =
            {
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 2,
                    UnitPrice = 6000,
                    UnitCost = 4000,
                    LineTotal = 12_000
                }
            },
            Payments =
            {
                new SalePayment { Method = "Tunai", Amount = 5_000, Detail = "Tunai" },
                new SalePayment { Method = "QRIS", Amount = 7_000, Detail = "QRIS" }
            }
        };
        sales.CreateSale(sale);
        Check("Split payment tersimpan", sale.PaymentMethod == "Campuran", sale.PaymentMethod);

        var loaded = sales.GetSale(sale.Id)!;
        Check("Dua baris pembayaran", loaded.Payments.Count == 2, loaded.Payments.Count.ToString());
        Check("Pembayaran campuran terbaca", loaded.IsSplitPayment, loaded.PaymentMethod);

        var receipt = new ReceiptService(new SettingsRepository()).BuildDocument(loaded);
        var receiptText = new TextRange(receipt.ContentStart, receipt.ContentEnd).Text;
        Check("Struk menampilkan member", receiptText.Contains("Member Uji"), "member tidak ada");
        Check("Struk menampilkan split payment",
            receiptText.Contains("Tunai") && receiptText.Contains("QRIS"), "pembayaran tidak ada");
        Check("Struk menampilkan poin", receiptText.Contains("Poin didapat"), "poin tidak ada");

        var afterMember = members.GetById(member.Id)!;
        Check("Poin member bertambah", afterMember.Points == 1, afterMember.Points.ToString());
        Check("Total belanja member", afterMember.TotalSpend == 12_000,
            afterMember.TotalSpend.ToString());

        var redeemSale = new Sale
        {
            Subtotal = 1_000,
            Total = 1_000,
            PaidAmount = 1_000,
            MemberId = member.Id,
            MemberName = member.Name,
            PointsRedeemed = 1,
            Items =
            {
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 1,
                    UnitPrice = 1_000,
                    UnitCost = 400,
                    LineTotal = 1_000
                }
            },
            Payments = { new SalePayment { Method = "Tunai", Amount = 1_000, Detail = "Tunai" } }
        };
        sales.CreateSale(redeemSale);
        var afterRedeem = members.GetById(member.Id)!;
        Check("Poin member berkurang setelah ditukar", afterRedeem.Points == 0,
            afterRedeem.Points.ToString());
        Check("Total belanja setelah penukaran", afterRedeem.TotalSpend == 13_000,
            afterRedeem.TotalSpend.ToString());

        Check("Kas tunai masuk ke drawer", cash.GetExpectedCash(shift.Id) == 105_000,
            cash.GetExpectedCash(shift.Id).ToString());

        var payments = new ReportRepository().GetPayments(DateTime.Today, DateTime.Today);
        Check("Laporan pembayaran split",
            payments.Any(p => p.Method == "Tunai") && payments.Any(p => p.Method == "QRIS"),
            string.Join(",", payments.Select(p => p.Method)));

        var closed = cash.Close(shift.Id, 105_000, "Tutup uji");
        Check("Shift ditutup tanpa selisih", closed.Difference == 0, closed.Difference?.ToString() ?? "null");

        var shift2 = cash.Open(100_000, "Pemilik", "Uji kas");
        cash.AddMovement(shift2.Id, "in", 50_000, "Kas masuk uji");
        cash.AddMovement(shift2.Id, "out", -20_000, "Kas keluar uji");
        Check("Kas expected dengan gerakan", cash.GetExpectedCash(shift2.Id) == 130_000,
            cash.GetExpectedCash(shift2.Id).ToString());
        var closed2 = cash.Close(shift2.Id, 129_000, "Uji selisih");
        Check("Selisih kas terhitung", closed2.Difference == -1_000,
            closed2.Difference?.ToString() ?? "null");
    }

    private static void TestAuth(SettingsRepository settings)
    {
        var auth = new AuthService(settings);
        var secret = auth.GenerateTotpSecret();
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var code = TotpService.ComputeCode(secret, step);

        Check("PIN format", auth.ValidatePinFormat("1234") && !auth.ValidatePinFormat("12"),
            "validasi PIN");
        auth.EnablePin("1234", secret, code);
        Check("PIN aktif", auth.PinEnabled, "pin tidak aktif");
        Check("PIN benar", auth.VerifyPin("1234"), "gagal verifikasi");
        Check("PIN salah", !auth.VerifyPin("9999"), "PIN salah diterima");

        auth.ResetPinWithTotp(code, "5678");
        Check("Reset PIN via TOTP", auth.VerifyPin("5678"), "PIN baru gagal");

        var replayRejected = false;
        try { auth.ResetPinWithTotp(code, "9999"); }
        catch { replayRejected = true; }
        Check("Kode TOTP tidak bisa dipakai ulang", replayRejected, "replay diterima");
    }

    private static void TestSupportToken(SettingsRepository settings)
    {
        var auth = new AuthService(settings);
        Check("Kunci publik bantuan tersedia", auth.SupportConfigured, "tidak tersedia");

        var request = auth.CreateSupportRequest();
        var requestJson = SupportTokenService.Base64UrlDecode(request);
        using var doc = JsonDocument.Parse(requestJson);
        var installId = doc.RootElement.GetProperty("installId").GetString()!;
        var nonce = doc.RootElement.GetProperty("nonce").GetString()!;

        var privateKeyPath = FindRepoFile(Path.Combine("tools", "SupportKey", "support-key.private.pem"))
                             ?? throw new FileNotFoundException("Kunci privat alat bantuan tidak ditemukan.");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privateKeyPath));
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            installId,
            nonce,
            exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var signature = rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var token = SupportTokenService.Base64UrlEncode(payload) + "." +
                    SupportTokenService.Base64UrlEncode(signature);

        var result = auth.ApplySupportToken(token);
        Check("Token bantuan diterima", result.Success, result.Message);

        var replay = auth.ApplySupportToken(token);
        Check("Token bantuan sekali pakai", !replay.Success, "token bisa dipakai ulang");
    }

    private static void TestBackup(SettingsRepository settings)
    {
        var backup = new BackupService(settings);
        var result = backup.BackupNow();
        Check("Backup berhasil", result.Success, result.Message);
        var files = Directory.Exists(settings.BackupFolder)
            ? Directory.GetFiles(settings.BackupFolder, "pos-*.db")
            : Array.Empty<string>();
        Check("File backup ada", files.Length >= 1, files.Length.ToString());
    }

    private static void TestReceipt(SettingsRepository settings)
    {
        var sales = new SaleRepository();
        var sale = sales.GetRecent(1).FirstOrDefault();
        if (sale is null)
        {
            Check("Struk", false, "tidak ada transaksi");
            return;
        }
        var receipt = new ReceiptService(settings);
        var document = receipt.BuildDocument(sale);
        Check("Dokumen struk dibuat", document.Blocks.Count > 0, document.Blocks.Count.ToString());

        var qris = QrisService.BuildWithAmount(settings.QrisPayload, 1000);
        _ = qris;
    }

    private static void TestRestore(SettingsRepository settings)
    {
        var backupFolder = Path.Combine(Path.GetTempPath(), "heepos-restore-" + Guid.NewGuid().ToString("N"));
        settings.BackupFolder = backupFolder;
        settings.BackupQuotaGb = 1;
        var backupResult = new BackupService(settings).BackupNow();
        Check("Backup untuk restore", backupResult.Success, backupResult.Message);

        var backupFile = Directory.Exists(backupFolder)
            ? Directory.GetFiles(backupFolder, "pos-*.db").OrderByDescending(f => f).FirstOrDefault()
            : null;
        Check("File backup restore tersedia", backupFile is not null, backupFile ?? "null");
        if (backupFile is null) return;

        var products = new ProductRepository();
        var marker = new Product
        {
            Barcode = "RESTORE-TEST",
            Name = "Produk Sebelum Restore",
            Unit = "pcs",
            CostPrice = 1000,
            SellPrice = 2000,
            Stock = 1
        };
        products.Save(marker);
        Check("Produk penanda dibuat", products.GetByBarcode(marker.Barcode) is not null, "tidak ada");

        var service = new RestoreService();
        var validation = service.Validate(backupFile);
        Check("Backup tervalidasi", validation.IsValid, validation.Message);
        Check("Metadata backup", validation.ProductCount >= 0 && validation.SaleCount >= 0,
            $"produk={validation.ProductCount} sales={validation.SaleCount}");

        var result = service.Restore(backupFile);
        Check("Restore database", result.Success, result.Message);
        Check("Data kembali ke backup", products.GetByBarcode(marker.Barcode) is null,
            "produk penanda masih ada");

        var badFile = Path.Combine(Path.GetTempPath(), "bukan-backup-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(badFile, "bukan database");
        Check("File bukan backup ditolak", !service.Validate(badFile).IsValid, "file teks diterima");
        File.Delete(badFile);
    }

    private static void TestBackupScheduler(SettingsRepository settings)
    {
        var folder = Path.Combine(Path.GetTempPath(), "heepos-sched-" + Guid.NewGuid().ToString("N"));
        settings.BackupFolder = folder;
        settings.BackupQuotaGb = 1;
        settings.BackupLastDate = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");

        using var scheduler = new BackupScheduler(new BackupService(settings), settings);
        scheduler.RunOnExit();

        var files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "pos-*.db")
            : Array.Empty<string>();
        Check("Backup saat keluar", files.Length == 1, $"jumlah={files.Length}");
        Check("Tanggal backup tercatat",
            settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd"),
            settings.BackupLastDate);

        scheduler.RunOnExit();
        files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "pos-*.db")
            : Array.Empty<string>();
        Check("Backup keluar tidak dobel", files.Length == 1, $"jumlah={files.Length}");

        var check = scheduler.CheckNow();
        Check("Scheduler tidak backup ulang", !check.Performed && check.Success,
            $"performed={check.Performed} success={check.Success}");
    }

    private static void TestAuditLogs(SettingsRepository settings)
    {
        settings.AddAudit("test.audit", "detail uji audit");
        var logs = settings.GetAuditLogs(1000);
        Check("Audit log tersimpan", logs.Any(e => e.Action == "test.audit"), logs.Count.ToString());
        Check("Audit produk/stok/penjualan tercatat",
            logs.Any(e => e.Action == "product.import") &&
            logs.Any(e => e.Action == "stock.in") &&
            logs.Any(e => e.Action == "sale.void"),
            string.Join(",", logs.Select(e => e.Action).Distinct()));
        Check("Audit backup tercatat", logs.Any(e => e.Action == "backup.success"), "tidak ada");
        Check("Label audit mudah dibaca",
            new AuditLogEntry { Action = "sale.void" }.ActionLabel == "Transaksi dibatalkan",
            new AuditLogEntry { Action = "sale.void" }.ActionLabel);
    }

    private static void TestBackupRetention(SettingsRepository settings)
    {
        var folder = Path.Combine(Path.GetTempPath(), "heepos-retention-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        settings.BackupFolder = folder;
        settings.BackupQuotaGb = 5;
        settings.BackupRetentionEnabled = true;
        settings.BackupRetentionDays = 30;

        var oldFile = Path.Combine(folder, "pos-20200101-120000.db");
        File.WriteAllText(oldFile, "backup lama");
        var recentDate = DateTime.Today.AddDays(-5);
        var recentFile = Path.Combine(folder, $"pos-{recentDate:yyyyMMdd}-120000.db");
        File.WriteAllText(recentFile, "backup baru");

        var result = new BackupService(settings).BackupNow();
        Check("Backup dengan retensi berhasil", result.Success, result.Message);
        Check("Backup lama dihapus", !File.Exists(oldFile), "masih ada");
        Check("Backup dalam batas retensi disimpan", File.Exists(recentFile), "terhapus");
        Check("Pesan retensi backup", result.Message.Contains("backup lama dihapus"), result.Message);

        settings.BackupRetentionEnabled = false;
    }

    private static void TestPinLockout(SettingsRepository settings)
    {
        var auth = new AuthService(settings);
        auth.SetPin("1234");
        for (var i = 0; i < 5; i++) auth.VerifyPin("0000");

        Check("PIN terkunci setelah 5 salah", auth.PinLockRemainingSeconds() > 0,
            auth.PinLockRemainingSeconds().ToString());
        Check("PIN benar ditolak saat terkunci", !auth.VerifyPin("1234"), "PIN diterima");

        settings.PinLockedUntil = Db.Iso(DateTime.Now.AddSeconds(-1));
        settings.PinFailedCount = 0;
        Check("PIN benar setelah kunci berakhir", auth.VerifyPin("1234"), "PIN ditolak");
        Check("Percobaan PIN salah dicatat",
            settings.GetAuditLogs(1000).Any(e => e.Action == "pin.failed"), "tidak ada audit");
    }

    private static void TestIntegrity()
    {
        var result = Db.CheckIntegrity();
        Check("Integritas database", result.Ok, result.Message);

        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA synchronous";
        var sync = Convert.ToInt32(cmd.ExecuteScalar() ?? -1);
        Check("SQLite synchronous FULL", sync == 2, sync.ToString());
    }

    private static void TestReportExport(string temp, SettingsRepository settings)
    {
        var reports = new ReportRepository();
        var today = DateTime.Today;
        var summary = reports.GetSummary(today, today);
        var daily = reports.GetDaily(today, today);
        var top = reports.GetTopProducts(today, today);
        var payments = reports.GetPayments(today, today);

        var path = Path.Combine(temp, "laporan-uji.xlsx");
        ReportExcelExporter.Export(path, settings.StoreName, today, today,
            summary, daily, top, payments);
        Check("File Excel laporan dibuat", File.Exists(path), path);

        using var workbook = new XLWorkbook(path);
        Check("Sheet laporan lengkap", workbook.Worksheets.Count == 4,
            workbook.Worksheets.Count.ToString());
        Check("Ringkasan laporan terisi",
            workbook.Worksheet("Ringkasan").Cell(6, 2).GetValue<long>() == summary.Transactions,
            workbook.Worksheet("Ringkasan").Cell(6, 2).GetValue<long>().ToString());
        Check("Sheet harian terisi",
            workbook.Worksheet("Harian").Cell(2, 3).GetValue<long>() >= 0,
            workbook.Worksheet("Harian").LastRowUsed()?.RowNumber().ToString() ?? "kosong");
    }

    private static void TestUpdateService(string temp, SettingsRepository settings)
    {
        var folder = Path.Combine(temp, "update-src");
        Directory.CreateDirectory(folder);
        var installer = Path.Combine(folder, "HeePOS-Setup-1.2.1.exe");
        File.WriteAllBytes(installer, new byte[] { 1, 2, 3, 4, 5 });
        var sha = UpdateService.ComputeSha256(installer);

        void WriteManifest(string version, string hash)
        {
            File.WriteAllText(Path.Combine(folder, "update.json"), JsonSerializer.Serialize(new
            {
                version,
                file = Path.GetFileName(installer),
                sha256 = hash,
                notes = "Catatan pembaruan uji"
            }));
        }

        var service = new UpdateService(settings);
        WriteManifest("1.2.1", sha);
        var available = service.Check(folder);
        Check("Pembaruan baru terdeteksi", available.Success && available.Available, available.Message);
        Check("Versi pembaruan terbaca", available.NewVersion == "1.2.1", available.NewVersion);
        Check("Lokasi installer pembaruan",
            string.Equals(available.InstallerPath, Path.GetFullPath(installer), StringComparison.OrdinalIgnoreCase),
            available.InstallerPath);
        Check("Checksum pembaruan tersimpan", available.Sha256 == sha, available.Sha256);

        WriteManifest("1.2.0", sha);
        var same = service.Check(folder);
        Check("Versi sama tidak dianggap pembaruan", same.Success && !same.Available, same.Message);

        WriteManifest("1.0.0", sha);
        var older = service.Check(folder);
        Check("Versi lama tidak dianggap pembaruan", older.Success && !older.Available, older.Message);

        WriteManifest("1.3.0", "deadbeef");
        var badHash = service.Check(folder);
        Check("Checksum pembaruan salah ditolak",
            !badHash.Success && badHash.Message.Contains("Checksum"), badHash.Message);

        var script = UpdateService.BuildUpdaterScript(installer, @"C:\Program Files\HeePOS\HeePOS.exe");
        Check("Skrip pembaruan valid",
            script.Contains("/VERYSILENT") && script.Contains("HeePOS.exe") &&
            script.Contains(installer), "skrip tidak lengkap");

        var empty = service.Check(Path.Combine(temp, "folder-tidak-ada"));
        Check("Folder pembaruan hilang ditolak", !empty.Success, empty.Message);
    }

    private static void TestChangelog()
    {
        Check("Versi aplikasi terpusat", AppInfo.Version == "1.2.0", AppInfo.Version);
        var changelog = AppInfo.GetChangelog();
        Check("Changelog terbaca", changelog.Contains("Riwayat Perubahan") && changelog.Contains("1.2.0"),
            changelog.Length.ToString());
    }

    private static void TestAppLog()
    {
        AppLog.Info("test", "pesan log uji");
        Check("Log aplikasi dibuat", File.Exists(AppLog.CurrentFile), AppLog.CurrentFile);
        var text = File.Exists(AppLog.CurrentFile) ? File.ReadAllText(AppLog.CurrentFile) : "";
        Check("Isi log aplikasi", text.Contains("pesan log uji"), text.Length.ToString());
    }

    private static void TestReceiptAdvanced(SettingsRepository settings, string temp)
    {
        var sale = new SaleRepository().GetRecent(1).FirstOrDefault();
        if (sale is null)
        {
            Check("Struk lanjutan", false, "tidak ada transaksi");
            return;
        }

        var logo = Path.Combine(temp, "logo-uji.png");
        File.WriteAllBytes(logo, QrisService.GeneratePng("logo-uji", 3));
        settings.ReceiptLogoPath = logo;

        var document = new ReceiptService(settings).BuildDocument(sale);
        Check("Logo tampil di struk", document.Blocks.OfType<BlockUIContainer>().Any(),
            document.Blocks.Count.ToString());

        var reprint = new ReceiptService(settings).BuildDocument(sale, reprint: true);
        var text = new TextRange(reprint.ContentStart, reprint.ContentEnd).Text;
        Check("Tanda SALINAN pada cetak ulang", text.Contains("SALINAN"), "tidak ada");

        settings.ReceiptLogoPath = "";
    }

    private static string? FindRepoFile(string relative)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
        }
        return null;
    }

    private static void SeedDemoData()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var sales = new SaleRepository();

        if (products.GetAll().Count > 0)
        {
            Console.WriteLine("Data sudah ada, seed dilewati.");
            return;
        }

        settings.StoreName = "Minimarket Sejahtera";
        settings.StoreAddress = "Jl. Merdeka No. 12, Jakarta";
        settings.StorePhone = "0812-3456-7890";
        settings.TaxEnabled = false;
        settings.ReceiptFooter = "Terima kasih, selamat berbelanja kembali!";
        settings.BackupFolder = AppPaths.DefaultBackupFolder;

        Product Add(string barcode, string name, string category, string unit,
            long cost, long price, long stock, long min)
        {
            var p = new Product
            {
                Barcode = barcode,
                Name = name,
                Category = category,
                Unit = unit,
                CostPrice = cost,
                SellPrice = price,
                Stock = stock,
                MinStock = min
            };
            products.Save(p);
            return p;
        }

        var indomie = Add("8991002100011", "Indomie Goreng", "Makanan", "pcs", 2800, 3500, 60, 10);
        var aqua = Add("8991002100028", "Aqua 600ml", "Minuman", "botol", 2500, 4000, 48, 10);
        var kopi = Add("8991002100035", "Kopi Kapal Api", "Minuman", "sachet", 1200, 2000, 80, 15);
        var susu = Add("8991002100042", "Susu UHT 1L", "Minuman", "kotak", 15000, 19000, 20, 5);
        var roti = Add("8991002100059", "Roti Tawar", "Makanan", "bungkus", 12000, 16000, 12, 4);
        var sabun = Add("8991002100066", "Sabun Mandi", "Perawatan", "pcs", 4000, 6000, 3, 6);

        products.StockIn(susu.Id, 12, 15200, "CV Sumber Susu", DateTime.Today.AddMonths(4), "Batch baru");

        Sale CreateSale(string method, params (Product Product, long Qty)[] lines)
        {
            var items = lines.Select(l => new SaleItem
            {
                ProductId = l.Product.Id,
                Barcode = l.Product.Barcode,
                Name = l.Product.Name,
                Qty = l.Qty,
                UnitPrice = l.Product.SellPrice,
                UnitCost = l.Product.CostPrice,
                DiscountAmount = 0,
                LineTotal = l.Product.SellPrice * l.Qty
            }).ToList();

            var subtotal = items.Sum(i => i.LineTotal);
            var sale = new Sale
            {
                Subtotal = subtotal,
                Total = subtotal,
                PaidAmount = method == "Tunai" ? 100000 : subtotal,
                ChangeAmount = method == "Tunai" ? 100000 - subtotal : 0,
                PaymentMethod = method,
                PaymentDetail = method == "Tunai" ? "Tunai" : method + " (dikonfirmasi manual)",
                Items = items
            };
            sales.CreateSale(sale);
            return sale;
        }

        CreateSale("Tunai", (indomie, 3), (aqua, 2), (kopi, 2));
        CreateSale("QRIS", (susu, 1), (roti, 1));
        CreateSale("Transfer", (indomie, 2), (aqua, 1), (sabun, 1));
        CreateSale("Tunai", (roti, 1), (kopi, 3));

        Console.WriteLine("Seed selesai: " + products.GetAll().Count + " produk, 4 transaksi.");
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (ok)
        {
            Console.WriteLine("PASS  " + name);
        }
        else
        {
            _failures++;
            Console.WriteLine("FAIL  " + name + " -> " + detail);
        }
    }
}
