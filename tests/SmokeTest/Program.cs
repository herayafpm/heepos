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

internal static partial class Program
{
    private static int _failures;
    private static int _checks;

    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("id-ID");

        if (args.Length == 2 && args[0] == "--layout")
            return RenderSmallScreens(args[1]);

        if (args.Length == 2 && args[0] == "--release-restore")
            return ReleaseRestoreTests.Run(args[1]);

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
            TestMemberReversalMigration();
            var settings = new SettingsRepository();
            settings.StoreName = "Toko Uji";
            settings.BackupFolder = Path.Combine(temp, "backup");
            settings.BackupQuotaGb = 1;

            TestAtomicSettings(settings);
            TestBackupQuota(settings);
            TestTotp();
            TestQris();
            TestProductsAndSales(settings);
            TestCartDiscountAndOpname(settings);
            TestExcel(temp);
            TestExcelEdgeCases(temp);
            TestSupplierAndPurchaseOrder();
            TestPartialPurchaseReceipt();
            TestStockOpname();
            TestInventoryImprovements(settings, temp);
            TestSplitPaymentMemberAndCash();
            TestPaymentChange();
            TestReturnSettlement();
            TestMemberReturns();
            TestSingleStoreFeatures(settings, temp);
            TestBatchLedger();
            TestBatchMigration(temp);
            TestStrictMoneyAndCheckout();
            TestCashInvariants();
            TestReturnReports(temp, settings);
            TestAuth(settings);
            TestTotpLockout(settings);
            TestHistoryPaging(settings);
            TestSupportToken(settings);
            TestResumableRecovery(settings);
            TestPurchaseDraftEditing();
            TestDocumentNumbersAndZero(settings);
            TestReportSnapshotsAndCancellation(settings);
            TestBackgroundBackup(settings);
            TestCancelableImport();
            TestAddSearchButton(settings);
            TestTransactionalAudit(settings);
            TestBackup(settings);
            TestReceipt(settings);
            TestRestore(settings);
            TestRestoreValidation(temp);
            TestAtomicRestore(temp);
            TestInstallerRestoreCommand(temp);
            TestBackupScheduler(settings);
            TestCategoryAndIndividualSettingsAudit(settings);
            TestBackupIntervals(settings);
            TestAuditLogs(settings);
            TestBackupRetention(settings);
            TestPinLockout(settings);
            TestIntegrity();
            TestReportExport(temp, settings);
            TestUpdateService(temp, settings);
            TestChangelog();
            TestAppLog();
            TestReceiptAdvanced(settings, temp);
            TestRestoreRequiresRestart(temp);
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine("FATAL: " + ex);
        }

        Console.WriteLine();
        Console.WriteLine($"Pemeriksaan dijalankan: {_checks}");
        Console.WriteLine(_failures == 0 ? "SEMUA TES LULUS" : $"{_failures} TES GAGAL");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestAtomicSettings(SettingsRepository settings)
    {
        settings.SetMany([("atomic.first", "old"), ("atomic.second", "old")]);
        void Sql(string sql)
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        Sql("CREATE TRIGGER reject_setting BEFORE UPDATE ON settings WHEN NEW.key='atomic.second' BEGIN SELECT RAISE(ABORT,'injected setting failure'); END");
        var failed = false;
        try { settings.SetMany([("atomic.first", "new"), ("atomic.second", "new")], "atomic rollback"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_setting"); }
        var reloaded = new SettingsRepository();
        Check("Settings batch rollback database dan cache", failed && settings.Get("atomic.first") == "old" &&
            settings.Get("atomic.second") == "old" && reloaded.Get("atomic.first") == "old" &&
            reloaded.Get("atomic.second") == "old", "rollback batch");
        Sql("CREATE TRIGGER reject_audit BEFORE INSERT ON audit_logs BEGIN SELECT RAISE(ABORT,'injected audit failure'); END");
        failed = false;
        try { settings.SetMany([("atomic.first", "audit-failed")], "audit rollback"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_audit"); }
        Check("Audit gagal membatalkan settings dan cache", failed && settings.Get("atomic.first") == "old" &&
            new SettingsRepository().Get("atomic.first") == "old", "audit rollback");
        Sql("CREATE TRIGGER reject_single BEFORE UPDATE ON settings WHEN NEW.key='atomic.first' BEGIN SELECT RAISE(ABORT,'injected single failure'); END");
        failed = false;
        try { settings.Set("atomic.first", "single-failed"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_single"); }
        Check("Set tunggal gagal tidak mencemari cache", failed && settings.Get("atomic.first") == "old", "cache unchanged");
        settings.SetMany([("atomic.first", "committed"), ("atomic.second", 1.25m)], "atomic committed");
        Check("Settings batch commit memakai kultur invariant", settings.Get("atomic.first") == "committed" &&
            new SettingsRepository().Get("atomic.second") == "1.25" &&
            settings.GetAuditLogs().Any(a => a.Detail == "atomic committed"), "commit + audit");
        Parallel.For(0, 24, i =>
        {
            settings.Set("parallel." + i, i);
            if (settings.GetLong("parallel." + i) != i) throw new InvalidOperationException("cache race");
        });
        Check("Cache settings aman saat baca/tulis serentak", new SettingsRepository().GetLong("parallel.23") == 23, "parallel cache");
    }

    private static void TestBackupQuota(SettingsRepository settings)
    {
        var folder = Path.Combine(AppPaths.DataDirectory, "backup-quota-tests");
        Directory.CreateDirectory(folder);
        settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1),
            ("backup.retention_enabled", true), ("backup.retention_days", 30), ("backup.last_date", "")]);
        var service = new BackupService(settings);
        var first = service.BackupNow();
        Check("Backup diterbitkan hanya setelah validasi", first.Success && Directory.GetFiles(folder, "pos-*.db").All(
            f => new RestoreService().Validate(f).IsValid), first.Message);
        var current = Directory.GetFiles(folder, "pos-*.db").Single();
        var recovery = Path.Combine(folder, "pos-20010101-120000.db");
        File.Move(current, recovery);
        var newestCorrupt = Path.Combine(folder, "pos-20020101-120000.db");
        File.WriteAllText(newestCorrupt, "corrupt newest backup");
        var unrelated = Path.Combine(folder, "pos-custom.db");
        File.WriteAllText(unrelated, "leave unrelated file alone");
        var filler = Path.Combine(folder, "pos-20000101-120000.db");
        var blocker = Path.Combine(folder, "unrelated-large.bin");
        try
        {
            using (var stream = File.Create(filler)) stream.SetLength(1024L * 1024 * 1024);
            settings.BackupRetentionEnabled = false;
            settings.BackupLastDate = "";
            var denied = service.BackupNow();
            Check("Kuota penuh tanpa retensi tidak menghapus backup", !denied.Success && File.Exists(filler) &&
                File.Exists(recovery) && settings.BackupLastDate == "", denied.Message);
            settings.BackupRetentionEnabled = true;
            File.Move(filler, blocker);
            File.WriteAllText(filler, "expired backup");
            var stillFull = service.BackupNow();
            Check("Retensi melindungi recovery point saat backup baru gagal", !stillFull.Success &&
                !File.Exists(filler) && File.Exists(recovery) && File.Exists(newestCorrupt) && File.Exists(blocker), stillFull.Message);
            File.Delete(blocker);
            using (var stream = File.Create(filler)) stream.SetLength(1024L * 1024 * 1024);
            var recovered = service.BackupNow();
            Check("Retensi membebaskan kuota sebelum backup", recovered.Success && !File.Exists(filler), recovered.Message);
            Check("Retensi sesudah backup menyimpan pengganti valid dan file asing", File.Exists(unrelated) &&
                Directory.GetFiles(folder, "pos-*.db").Any(f => new RestoreService().Validate(f).IsValid), "valid replacement");
            var count = Directory.GetFiles(folder, "pos-*.db").Length;
            Check("Backup berulang tidak menimpa file lama", service.BackupNow().Success &&
                Directory.GetFiles(folder, "pos-*.db").Length == count + 1, "unique target");
            Check("File backup parsial dibersihkan", Directory.GetFiles(folder, "*.partial-*").Length == 0, "staging cleanup");
        }
        finally
        {
            if (File.Exists(filler)) File.Delete(filler);
            if (File.Exists(blocker)) File.Delete(blocker);
        }

        var invalidFolder = Path.Combine(folder, "invalid-only");
        Directory.CreateDirectory(invalidFolder);
        settings.BackupFolder = invalidFolder;
        var invalid = Path.Combine(invalidFolder, "pos-20000101-120000.db");
        File.WriteAllText(invalid, "invalid backup");
        // Invalid backups must not authorize pruning before a valid replacement exists.
        var invalidFiller = Path.Combine(invalidFolder, "unrelated.bin");
        try
        {
            using (var stream = File.Create(invalidFiller)) stream.SetLength(1024L * 1024 * 1024);
            var result = service.BackupNow();
            Check("Tanpa recovery point valid retensi tidak menghapus data", !result.Success && File.Exists(invalid), result.Message);
        }
        finally { File.Delete(invalidFiller); }
        settings.BackupQuotaGb = long.MaxValue;
        var overflow = service.BackupNow();
        Check("Kuota tidak valid ditolak tanpa overflow", !overflow.Success && overflow.Message.Contains("Kuota"), overflow.Message);
        settings.SetMany([("backup.folder", Path.Combine(AppPaths.DataDirectory, "backup")),
            ("backup.quota_gb", 1), ("backup.retention_enabled", false), ("backup.last_date", "")]);
    }

    private static void TestCartDiscountAndOpname(SettingsRepository settings)
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
        var cashier = new CashierViewModel(products, sales, settings, dialogs,
            new MemberRepository(), new CashDrawerRepository());
        var product = new Product { Barcode = "DISCOUNT-QTY", Name = "Diskon Qty",
            SellPrice = 10_000, CostPrice = 5_000, Stock = 10 };
        products.Save(product);
        cashier.AddProduct(product);
        var item = cashier.Items[0];
        item.Qty = 2;
        item.DiscountAmount = 15_000;
        item.Qty = 1;
        Check("Diskon dibatasi setelah qty turun", item.DiscountAmount == 10_000 && item.LineTotal == 0,
            $"diskon={item.DiscountAmount} total={item.LineTotal}");
        Check("Ringkasan mengikuti diskon qty", cashier.Subtotal == 0 && cashier.ItemDiscountTotal == 10_000,
            $"subtotal={cashier.Subtotal} diskon={cashier.ItemDiscountTotal}");
        item.Qty = 2;
        Check("Qty naik tidak menghidupkan diskon lama", item.DiscountAmount == 10_000 && item.LineTotal == 10_000,
            item.LineTotal.ToString());
        var invalidSale = new Sale { Total = 5_000, PaidAmount = 5_000,
            Items = { new SaleItem { ProductId = product.Id, Qty = 1, UnitPrice = 10_000,
                DiscountAmount = 15_000, LineTotal = -5_000 } } };
        var rejected = false;
        try { sales.CreateSale(invalidSale); }
        catch (InvalidOperationException) { rejected = true; }
        Check("Repository menolak item negatif tanpa mengubah stok", rejected && products.GetById(product.Id)!.Stock == 10,
            $"ditolak={rejected}");

        if (System.Windows.Application.Current is null)
        {
            var app = new HeePOS.App();
            app.InitializeComponent();
            app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        }
        var opname = new HeePOS.Views.StockOpnameDialog(new[] { product }, new StockOpnameRepository(), dialogs);
        var grid = (System.Windows.Controls.DataGrid)opname.FindName("RowsGrid");
        Check("Kolom stok fisik opname dapat diedit", !grid.IsReadOnly && !grid.Columns[3].IsReadOnly &&
            grid.Columns[0].IsReadOnly && grid.Columns[2].IsReadOnly, $"readonly={grid.IsReadOnly}");
        opname.Close();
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
        Check("Batch kedaluwarsa", products.GetBatches(product.Id).Count(b => b.ExpiryDate.HasValue) == 1,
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
        Check("Laporan penjualan", summary.NetSales == 4000, summary.NetSales.ToString());
        Check("Laporan retur", summary.Refunds == 4000, summary.Refunds.ToString());
        Check("Laporan laba", summary.Profit == 4000 - 3167,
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

    private static void TestPartialPurchaseReceipt()
    {
        var suppliers = new SupplierRepository();
        var supplier = new Supplier { Name = "Partial PO Supplier" }; suppliers.Save(supplier);
        var products = new ProductRepository();
        var product = new Product { Barcode = "PARTIAL-PO", Name = "Partial product", Unit = "pcs", SellPrice = 2000 };
        products.Save(product);
        var orders = new PurchaseOrderRepository();
        var order = new PurchaseOrder { SupplierId = supplier.Id, Items = {
            new PurchaseOrderItem { ProductId = product.Id, Name = product.Name, Barcode = product.Barcode, Qty = 10, UnitCost = 1000 } } };
        orders.Save(order);
        var item = orders.GetById(order.Id)!.Items.Single();
        var expiry = new DateTime(2028, 1, 15);
        orders.Receive(order.Id, new[] { new PurchaseReceiptLine(item.Id, 4, expiry) });
        var partial = orders.GetById(order.Id)!;
        Check("PO parsial mempertahankan sisa", partial.Status == "PartiallyReceived" && partial.ReceivedAt is null &&
            partial.Items.Single().RemainingQty == 6 && products.GetById(product.Id)!.Stock == 4, partial.Status);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT qty_remaining FROM product_batches WHERE product_id=$p AND expiry_date='2028-01-15'";
            cmd.AddParam("$p", product.Id);
            Check("Expiry penerimaan tersimpan pada batch", Convert.ToInt64(cmd.ExecuteScalar()) == 4, "batch expiry");
        }
        foreach (var invalid in new[] {
            new[] { new PurchaseReceiptLine(item.Id, 7) },
            new[] { new PurchaseReceiptLine(item.Id, 0) },
            new[] { new PurchaseReceiptLine(item.Id, 1), new PurchaseReceiptLine(item.Id, 1) },
            new[] { new PurchaseReceiptLine(item.Id, 1), new PurchaseReceiptLine(long.MaxValue, 1) } })
        {
            var rejected = false;
            try { orders.Receive(order.Id, invalid); } catch (InvalidOperationException) { rejected = true; }
            Check("Penerimaan invalid rollback stok dan qty", rejected && products.GetById(product.Id)!.Stock == 4 &&
                orders.GetById(order.Id)!.Items.Single().ReceivedQty == 4, "invalid receipt");
        }
        var editRejected = false;
        try { orders.Save(partial); } catch (InvalidOperationException) { editRejected = true; }
        Check("PO parsial tidak dapat diedit", editRejected, "edit partial");
        orders.Receive(order.Id);
        var complete = orders.GetById(order.Id)!;
        Check("Penerimaan sisa menutup PO", complete.Status == "Received" && complete.ReceivedAt.HasValue &&
            complete.Items.Single().RemainingQty == 0 && products.GetById(product.Id)!.Stock == 10, complete.Status);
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
                    UnitPrice = 6_000,
                    UnitCost = 4_000,
                    DiscountAmount = 5_000,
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
        var x = cash.GetReport(shift2.Id, false);
        Check("Laporan X konsisten tanpa menutup kas", !x.IsFinal && x.ExpectedCash == 130_000 && cash.GetOpenShift()!.Id == shift2.Id);
        Check("Laporan X memuat rincian dan penanda sementara", InventoryDocuments.CashShift(x).Contains("Snapshot sementara") && x.Movements.Count == 2);
        bool earlyZRejected = false;
        try { cash.GetReport(shift2.Id, true); } catch (InvalidOperationException) { earlyZRejected = true; }
        Check("Laporan Z menolak shift terbuka", earlyZRejected);
        var closed2 = cash.Close(shift2.Id, 129_000, "Uji selisih");
        var z = cash.GetReport(shift2.Id, true);
        Check("Laporan Z memakai saldo penutupan", z.IsFinal && z.ExpectedCash == 130_000 && z.Shift.Difference == -1000);
        Check("Laporan Z dapat dicetak ulang konsisten", InventoryDocuments.CashShift(z).Contains("Kas fisik:") && cash.GetReport(shift2.Id, true).ExpectedCash == z.ExpectedCash);
        Check("Snapshot X lama tidak berubah setelah penutupan", !x.IsFinal && x.Shift.ClosedAt is null);
        bool closedXRejected = false;
        try { cash.GetReport(shift2.Id, false); } catch (InvalidOperationException) { closedXRejected = true; }
        Check("Laporan X menolak shift tertutup", closedXRejected);
        Check("Selisih kas terhitung", closed2.Difference == -1_000,
            closed2.Difference?.ToString() ?? "null");
    }

    private static void TestPaymentChange()
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "CHANGE-ITEM", Name = "Uji Kembalian",
            Stock = 20, SellPrice = 100_000, CostPrice = 50_000 };
        products.Save(product);
        var sales = new SaleRepository();
        var cash = new CashDrawerRepository();
        var reports = new ReportRepository();
        var shift = cash.Open(200_000, "Uji", "Regresi kembalian");
        Sale Make(params SalePayment[] payments) => new()
        {
            Subtotal = 100_000, Total = 100_000, ShiftId = shift.Id,
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = 1, UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000 } },
            Payments = payments.ToList()
        };
        var before = reports.GetPayments(DateTime.Today, DateTime.Today).ToDictionary(p => p.Method, p => p.Total);
        var split = Make(new SalePayment { Method = "Tunai", Amount = 100_000 },
            new SalePayment { Method = "QRIS", Amount = 50_000 });
        sales.CreateSale(split);
        Check("Split menghitung kembalian dari nominal bayar", split.ChangeAmount == 50_000 && split.PaidAmount == 150_000,
            $"kembali={split.ChangeAmount} bayar={split.PaidAmount}");
        Check("Kas split dikurangi kembalian", cash.GetExpectedCash(shift.Id) == 250_000,
            cash.GetExpectedCash(shift.Id).ToString());
        var after = reports.GetPayments(DateTime.Today, DateTime.Today).ToDictionary(p => p.Method, p => p.Total);
        Check("Laporan split memakai penerimaan bersih", after["Tunai"] - before.GetValueOrDefault("Tunai") == 50_000 &&
            after["QRIS"] - before.GetValueOrDefault("QRIS") == 50_000, string.Join(",", after));
        sales.VoidSale(split.Id, "Regresi void dengan kembalian");
        Check("Void split hanya mengembalikan tunai bersih", cash.GetExpectedCash(shift.Id) == 200_000,
            cash.GetExpectedCash(shift.Id).ToString());
        var pureCash = Make(new SalePayment { Method = "Tunai", Amount = 150_000 });
        sales.CreateSale(pureCash);
        Check("Tunai biasa mencatat kembalian dan kas bersih", pureCash.ChangeAmount == 50_000 &&
            cash.GetExpectedCash(shift.Id) == 300_000, cash.GetExpectedCash(shift.Id).ToString());
        var duplicateCash = Make(new SalePayment { Method = "Tunai", Amount = 70_000 },
            new SalePayment { Method = "Tunai", Amount = 80_000 });
        var cashBeforeDuplicate = reports.GetPayments(DateTime.Today, DateTime.Today).Single(p => p.Method == "Tunai").Total;
        sales.CreateSale(duplicateCash);
        Check("Laporan mengurangi kembalian sekali per transaksi", reports.GetPayments(DateTime.Today, DateTime.Today)
            .Single(p => p.Method == "Tunai").Total - cashBeforeDuplicate == 100_000, "pembayaran tunai ganda");
        foreach (var invalid in new[]
        {
            Make(new SalePayment { Method = "QRIS", Amount = 150_000 }),
            Make(new SalePayment { Method = "Tunai", Amount = 1_000 }, new SalePayment { Method = "QRIS", Amount = 150_000 }),
            Make(new SalePayment { Method = "Tunai", Amount = 99_000 }),
            Make(new SalePayment { Method = "Tunai", Amount = -100_000 }),
            Make(new SalePayment { Method = "TidakValid", Amount = 100_000 })
        })
        {
            var stock = products.GetById(product.Id)!.Stock;
            var expected = cash.GetExpectedCash(shift.Id);
            var rejected = false;
            try { sales.CreateSale(invalid); } catch (InvalidOperationException) { rejected = true; }
            Check("Pembayaran invalid ditolak tanpa mutasi stok/kas", rejected &&
                products.GetById(product.Id)!.Stock == stock && cash.GetExpectedCash(shift.Id) == expected,
                string.Join(" + ", invalid.Payments.Select(p => $"{p.Method}:{p.Amount}")));
        }
        cash.Close(shift.Id, cash.GetExpectedCash(shift.Id), "Selesai regresi");
    }

    private static void TestReturnSettlement()
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "RETURN-ALLOCATION", Name = "Retur alokasi",
            Stock = 10, SellPrice = 5_000, CostPrice = 2_000 };
        products.Save(product);
        var cash = new CashDrawerRepository();
        var shift = cash.Open(100_000, "Uji", "Retur bertahap");
        var sales = new SaleRepository();
        var sale = new Sale { Subtotal = 15_000, TransactionDiscount = 5_000, MemberDiscount = 1_000,
            TaxRate = 11.122m, TaxAmount = 1_001, Total = 10_001, ShiftId = shift.Id,
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name, Qty = 3,
                UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 15_000 } },
            Payments = { new SalePayment { Method = "Tunai", Amount = 10_000 },
                new SalePayment { Method = "QRIS", Amount = 4_001 } } };
        sales.CreateSale(sale);
        long refunded = 0, cashRefunded = 0;
        for (var i = 0; i < 3; i++)
        {
            var loaded = sales.GetSale(sale.Id)!;
            var item = loaded.Items[0];
            var preview = new ReturnRow(item, loaded) { QtyText = "1" };
            var result = sales.CreateReturn(sale.Id, new Dictionary<long, long> { [item.Id] = 1 }, true, "Regresi");
            refunded += result.RefundAmount;
            cashRefunded += result.CashRefund;
            Check("Pratinjau retur sama dengan refund tersimpan", preview.Amount == result.RefundAmount,
                $"preview={preview.Amount} aktual={result.RefundAmount}");
            Check("Retur bertahap tidak melebihi tunai bersih", cashRefunded <= 6_000 &&
                cash.GetExpectedCash(shift.Id) == 106_000 - cashRefunded, cashRefunded.ToString());
        }
        Check("Retur penuh memulihkan nominal termasuk pajak/diskon tanpa sisa", refunded == 10_001 &&
            cashRefunded == 6_000 && products.GetById(product.Id)!.Stock == 10, refunded.ToString());
        var rejected = false;
        try { sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "Duplikat"); }
        catch (InvalidOperationException) { rejected = true; }
        Check("Retur ulang setelah penuh ditolak", rejected && cash.GetExpectedCash(shift.Id) == 100_000, "retur penuh");
        cash.Close(shift.Id, 100_000, "Selesai");
        foreach (var total in new long[] { 7, 9, 10 })
        {
            var example = new Sale { Total = total, Items = {
                new SaleItem { Id = 1, Qty = 1, LineTotal = 3 },
                new SaleItem { Id = 2, Qty = 2, LineTotal = 6 } } };
            Check("Alokasi antarbarang tepat untuk diskon/pajak termasuk/eksklusif",
                example.Items.Sum(item => ReturnSettlement.ItemRefund(example, item, item.Qty)) == total, total.ToString());
        }
    }

    private static void TestMemberReversalMigration()
    {
        // The smoke process always uses its own temporary database.
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = DropSchema6 + "DROP TABLE sale_item_batches; DROP TABLE member_sale_reversals; DROP INDEX ux_cash_one_open; PRAGMA user_version=2; INSERT INTO settings(key,value) VALUES('test.migration','preserved')";
            cmd.ExecuteNonQuery();
        }
        Db.Initialize();
        using var migrated = Db.Open();
        using var check = migrated.CreateCommand();
        check.CommandText = "SELECT value FROM settings WHERE key='test.migration'";
        Check("Migrasi v2 ke skema terkini mempertahankan data", Db.GetSchemaVersion() == Db.CurrentSchemaVersion &&
            check.ExecuteScalar()?.ToString() == "preserved", "migrasi member");
        check.CommandText = "SELECT COUNT(*) FROM member_sale_reversals";
        Check("Ledger pembalikan tersedia setelah migrasi", Convert.ToInt64(check.ExecuteScalar()) == 0, "ledger awal");
        Check("Migrasi membuat backup database lama", Directory.GetFiles(AppPaths.DataDirectory,
            "pos-sebelum-update-*.db").Length > 0, "backup migrasi");
    }

    private static void TestMemberReturns()
    {
        var members = new MemberRepository();
        var member = new Member { Name = "Retur Member", Points = 5 };
        members.Save(member);
        var products = new ProductRepository();
        var product = new Product { Barcode = "MEMBER-RETURN", Name = "Poin retur",
            Stock = 30, SellPrice = 10_000, CostPrice = 4_000 };
        products.Save(product);
        var sales = new SaleRepository();
        Sale Make(long earned, long redeemed, long qty = 1) => new()
        {
            MemberId = member.Id, MemberName = member.Name, PointsEarned = earned,
            PointsRedeemed = redeemed, Subtotal = qty * 10_000, Total = qty * 10_000,
            PaidAmount = qty * 10_000, Items = { new SaleItem { ProductId = product.Id,
                Qty = qty, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = qty * 10_000 } }
        };
        var sale = sales.CreateSale(Make(3, 5, 3));
        for (var i = 1; i <= 3; i++)
        {
            sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "Retur member");
            var current = members.GetById(member.Id)!;
            Check("Poin dan belanja dibalik kumulatif pada retur sebagian", current.Points == 3 - i + (5 * i / 3) &&
                current.TotalSpend == (3 - i) * 10_000, $"poin={current.Points} belanja={current.TotalSpend}");
        }
        var repeatRejected = false;
        try { sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "Ulang"); }
        catch (InvalidOperationException) { repeatRejected = true; }
        Check("Retur ulang tidak mengembalikan poin dua kali", repeatRejected && members.GetById(member.Id)!.Points == 5, "poin setelah penuh");

        // Earn, spend the earned points, then return the source purchase.
        var source = sales.CreateSale(Make(3, 0));
        sales.CreateSale(Make(0, 8));
        sales.CreateReturn(source.Id, new Dictionary<long, long> { [source.Items[0].Id] = 1 }, false, "Poin sudah dipakai");
        Check("Pembalikan poin yang sudah dipakai menyimpan kekurangan", members.GetById(member.Id)!.Points == -3,
            members.GetById(member.Id)!.Points.ToString());
        var stockBefore = products.GetById(product.Id)!.Stock;
        var countBefore = sales.GetRecent(1000).Count;
        var rejected = false;
        try { sales.CreateSale(Make(10, 1)); } catch (InvalidOperationException) { rejected = true; }
        Check("Saldo kurang tidak ditutupi poin baru dan seluruh transaksi rollback", rejected &&
            products.GetById(product.Id)!.Stock == stockBefore && sales.GetRecent(1000).Count == countBefore &&
            members.GetById(member.Id)!.Points == -3, "penukaran saldo kurang");
        sales.CreateSale(Make(4, 0));
        Check("Poin belanja berikutnya menutup kekurangan", members.GetById(member.Id)!.Points == 1, "saldo setelah accrual");
        var voidSource = sales.CreateSale(Make(2, 1));
        sales.VoidSale(voidSource.Id, "Regresi void poin");
        Check("Void tetap membalikkan poin secara tepat", members.GetById(member.Id)!.Points == 1, "void poin");
        members.SetActive(member.Id, false);
        var inactiveRejected = false;
        try { sales.CreateSale(Make(0, 0)); } catch (InvalidOperationException) { inactiveRejected = true; }
        Check("Member nonaktif ditolak saat commit", inactiveRejected, "member nonaktif");
    }

    private static void TestReturnReports(string temp, SettingsRepository settings)
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "REPORT-RETURN", Name = "Laporan retur", Stock = 10,
            SellPrice = 12_000, CostPrice = 5_000 };
        products.Save(product);
        var sales = new SaleRepository();
        var sale = sales.CreateSale(new Sale { Subtotal = 22_000, ItemDiscountTotal = 2_000,
            TransactionDiscount = 2_000, MemberDiscount = 1_000, TaxAmount = 1_900, Total = 20_900,
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name, Qty = 2,
                UnitPrice = 12_000, DiscountAmount = 2_000, LineTotal = 22_000, UnitCost = 5_000 } },
            Payments = { new SalePayment { Method = "Tunai", Amount = 15_000 },
                new SalePayment { Method = "QRIS", Amount = 10_000 } } });
        var first = sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "Utuh");
        var second = sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, false, "Rusak");
        var day = new DateTime(2001, 1, 1);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE sales SET created_at=$day WHERE id=$sale; UPDATE sale_returns SET created_at=$next WHERE id=$first; UPDATE sale_returns SET created_at=$last WHERE id=$second";
            cmd.AddParam("$day", Db.Iso(day)); cmd.AddParam("$sale", sale.Id);
            cmd.AddParam("$next", Db.Iso(day.AddDays(1))); cmd.AddParam("$first", first.Id);
            cmd.AddParam("$last", Db.Iso(day.AddDays(2))); cmd.AddParam("$second", second.Id);
            cmd.ExecuteNonQuery();
        }
        var reports = new ReportRepository();
        var sold = reports.GetSummary(day, day);
        Check("Laporan bruto sebelum diskon item", sold.GrossSales == 24_000 && sold.Discounts == 5_000 &&
            sold.NetSales == 20_900 && sold.Tax == 1_900 && sold.Cost == 10_000 && sold.Profit == 9_000,
            $"bruto={sold.GrossSales} diskon={sold.Discounts} laba={sold.Profit}");
        var returned = reports.GetSummary(day.AddDays(1), day.AddDays(1));
        Check("Retur hari berikutnya mengurangi penjualan pajak dan biaya", returned.Transactions == 0 &&
            returned.Returns == 1 && returned.NetSales == -10_450 && returned.Tax == -950 &&
            returned.Cost == -5_000 && returned.Profit == -4_500, returned.Profit.ToString());
        var damaged = reports.GetSummary(day.AddDays(2), day.AddDays(2));
        Check("Barang rusak tidak membalik biaya stok", damaged.NetSales == -10_450 && damaged.Cost == 0 &&
            damaged.Profit == -9_500, damaged.Profit.ToString());
        var all = reports.GetSummary(day, day.AddDays(2));
        var daily = reports.GetDaily(day, day.AddDays(2));
        var payments = reports.GetPayments(day, day.AddDays(2));
        Check("Ringkasan harian dan pembayaran dapat direkonsiliasi", all.NetSales == 0 && all.Tax == 0 &&
            all.Cost == 5_000 && all.Profit == -5_000 && daily.Count == 3 &&
            daily.Sum(p => p.Total) == all.NetSales && daily.Sum(p => p.Profit) == all.Profit &&
            payments.Sum(p => p.Total) == all.NetSales, $"net={all.NetSales} laba={all.Profit}");
        var returnPayments = reports.GetPayments(day.AddDays(2), day.AddDays(2));
        Check("Laporan refund mengikuti batas tunai kumulatif", returnPayments.Single(p => p.Method == "Tunai").Total == -450 &&
            returnPayments.Single(p => p.Method == "QRIS").Total == -10_000, "refund kedua");
        var top = reports.GetTopProducts(day, day.AddDays(2));
        Check("Produk terlaris setelah retur penuh bernilai nol", top.Count == 1 && top[0].Qty == 0 && top[0].Revenue == 0,
            string.Join(",", top.Select(p => p.Revenue)));
        var file = Path.Combine(temp, "laporan-retur-regresi.xlsx");
        ReportExcelExporter.Export(file, settings.StoreName, day, day.AddDays(2), all, daily, top, payments);
        using var workbook = new XLWorkbook(file);
        Check("Excel memakai nilai setelah retur yang sama dengan layar", workbook.Worksheet("Ringkasan").Cell(10, 2).GetValue<long>() == 0 &&
            workbook.Worksheet("Ringkasan").Cell(11, 2).GetValue<long>() == -5_000, file);
    }

    private static void TestBatchLedger()
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "BATCH-LEDGER", Name = "Batch FEFO", Stock = 5,
            SellPrice = 10_000, CostPrice = 4_000, TrackExpiry = true };
        products.Save(product);
        var early = DateTime.Today.AddDays(5);
        var late = DateTime.Today.AddDays(15);
        products.StockIn(product.Id, 3, 4_000, "", late, "Late");
        products.StockIn(product.Id, 2, 4_000, "", early, "Early");
        void Balanced(string label)
        {
            var batches = products.GetBatches(product.Id, onlyAvailable: false);
            Check("Saldo batch sesuai stok: " + label, batches.All(b => b.QtyRemaining >= 0) &&
                batches.Sum(b => b.QtyRemaining) == products.GetById(product.Id)!.Stock,
                $"batch={batches.Sum(b => b.QtyRemaining)} stok={products.GetById(product.Id)!.Stock}");
        }
        var sales = new SaleRepository();
        Sale Sell(long qty) => sales.CreateSale(new Sale { Subtotal = qty * 10_000, Total = qty * 10_000,
            PaidAmount = qty * 10_000, Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = qty, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = qty * 10_000 } } });
        Balanced("stok awal/masuk");
        var sale = Sell(4);
        var dated = products.GetBatches(product.Id, false);
        Check("Penjualan FEFO mengambil batch terdekat dahulu", dated.Single(b => b.ExpiryDate == early).QtyRemaining == 0 &&
            dated.Single(b => b.ExpiryDate == late).QtyRemaining == 1, "FEFO");
        Balanced("penjualan");
        sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, false, "Rusak");
        Balanced("retur rusak");
        sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 2 }, true, "Utuh");
        dated = products.GetBatches(product.Id, false);
        Check("Retur memulihkan tanggal asal dan melewati unit rusak", dated.Single(b => b.ExpiryDate == early).QtyRemaining == 1 &&
            dated.Single(b => b.ExpiryDate == late).QtyRemaining == 2, "batch retur");
        Balanced("retur bertahap");
        var beforeVoid = products.GetBatches(product.Id, false).ToDictionary(b => b.Id, b => b.QtyRemaining);
        var voided = Sell(3); sales.VoidSale(voided.Id, "Uji batch");
        Check("Void memulihkan batch asal tepat", products.GetBatches(product.Id, false)
            .All(b => beforeVoid[b.Id] == b.QtyRemaining), "void batch");
        products.AdjustStock(product.Id, -2, "Kurang fisik"); Balanced("koreksi kurang");
        products.AdjustStock(product.Id, 4, "Lebih fisik"); Balanced("koreksi lebih");
        new StockOpnameRepository().Commit(new Dictionary<long, long> { [product.Id] = 2 }, "Opname"); Balanced("opname kurang");
        new StockOpnameRepository().Commit(new Dictionary<long, long> { [product.Id] = 6 }, "Opname"); Balanced("opname lebih");
        var supplier = new Supplier { Name = "Pemasok Batch" }; new SupplierRepository().Save(supplier);
        var orders = new PurchaseOrderRepository();
        var order = new PurchaseOrder { SupplierId = supplier.Id, Items = {
            new PurchaseOrderItem { ProductId = product.Id, Name = product.Name, Qty = 3, UnitCost = 4_000 } } };
        orders.Save(order); orders.Receive(order.Id); Balanced("penerimaan PO");
        var rollbackStock = products.GetById(product.Id)!.Stock;
        var rejected = false;
        try { Sell(rollbackStock + 1); } catch (InvalidOperationException) { rejected = true; }
        Check("Penjualan gagal tidak mengubah batch", rejected && products.GetById(product.Id)!.Stock == rollbackStock, "rollback");
        Balanced("rollback");
        var beforeFailure = products.GetBatches(product.Id, false).ToDictionary(b => b.Id, b => b.QtyRemaining);
        var partialRejected = false;
        try
        {
            sales.CreateSale(new Sale { Total = 20_000, PaidAmount = 20_000, Items = {
                new SaleItem { ProductId = product.Id, Qty = 1, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000 },
                new SaleItem { ProductId = product.Id, Qty = rollbackStock + 1, UnitPrice = 10_000, UnitCost = 4_000,
                    LineTotal = (rollbackStock + 1) * 10_000 } } });
        }
        catch (InvalidOperationException) { partialRejected = true; }
        Check("Gagal di item berikutnya membatalkan batch item pertama", partialRejected &&
            products.GetBatches(product.Id, false).All(b => beforeFailure[b.Id] == b.QtyRemaining), "rollback batch parsial");
    }

    private static void TestBatchMigration(string temp)
    {
        var baseline = Path.Combine(temp, "batch-baseline.db");
        using (var source = Db.Open())
        using (var dest = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + baseline + ";Pooling=False"))
        { dest.Open(); source.BackupDatabase(dest); }
        var legacy = Path.Combine(temp, "batch-v3.db"); File.Copy(baseline, legacy);
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacy + ";Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = DropSchema6 + """
                DROP TABLE sale_item_batches; DROP INDEX ux_cash_one_open; PRAGMA user_version=3;
                INSERT INTO products(barcode,name,stock,created_at,updated_at) VALUES('LEGACY-EXCESS','Excess',5,'2001-01-01','2001-01-01');
                INSERT INTO product_batches(product_id,expiry_date,qty_remaining,created_at)
                    VALUES(last_insert_rowid(),'2030-01-01',9,'2001-01-01');
                INSERT INTO products(barcode,name,stock,created_at,updated_at) VALUES('LEGACY-DEFICIT','Deficit',10,'2001-01-01','2001-01-01');
                INSERT INTO product_batches(product_id,expiry_date,qty_remaining,created_at)
                    VALUES(last_insert_rowid(),'2030-01-01',2,'2001-01-01');
                """;
            cmd.ExecuteNonQuery();
        }
        var hash = UpdateService.ComputeSha256(legacy);
        var restore = new RestoreService();
        try
        {
            var result = restore.Restore(legacy);
            Check("Migrasi batch v3 ke v4 tidak mengubah sumber backup", result.Success &&
                Db.GetSchemaVersion() == Db.CurrentSchemaVersion && UpdateService.ComputeSha256(legacy) == hash, result.Message);
            var products = new ProductRepository();
            var excess = products.GetByBarcode("LEGACY-EXCESS")!;
            var deficit = products.GetByBarcode("LEGACY-DEFICIT")!;
            Check("Migrasi membatasi batch berlebih pada stok aktual", excess.Stock == 5 &&
                products.GetBatches(excess.Id).Sum(b => b.QtyRemaining) == 5, "excess");
            var batches = products.GetBatches(deficit.Id);
            Check("Migrasi mengisi kekurangan dengan batch tanpa tanggal", deficit.Stock == 10 &&
                batches.Sum(b => b.QtyRemaining) == 10 && batches.Single(b => b.ExpiryDate is null).QtyRemaining == 8,
                "deficit");
        }
        finally
        {
            var restored = restore.Restore(baseline);
            if (!restored.Success) throw new InvalidOperationException(restored.Message);
        }
    }

    private static void TestStrictMoneyAndCheckout()
    {
        foreach (var pair in new[] { ("1000", 1000L), ("1.000", 1000L), ("Rp 1.000,00", 1000L),
            ("0", 0L), (long.MaxValue.ToString(CultureInfo.InvariantCulture), long.MaxValue) })
            Check("Nominal valid tetap terbaca", Money.TryParse(pair.Item1, out var parsed) && parsed == pair.Item2, pair.Item1);
        foreach (var input in new[] { "-100", "+100", "12,5", "1.00", "1,000", "abc100", "1e3", "1 000", "9223372036854775808" })
            Check("Nominal ambigu/negatif/overflow ditolak", !Money.TryParse(input, out _), input);
        var box = new System.Windows.Controls.TextBox { Text = "-100" };
        MoneyInput.SetIsEnabled(box, true);
        Check("Formatter tidak mengubah input negatif menjadi positif", box.Text == "-100", box.Text);
        box.Text = "1234567890123456789";
        Check("Formatter tidak memotong digit nominal", Money.TryParse(box.Text, out var full) && full == 1234567890123456789L, box.Text);
        var products = new ProductRepository(); var sales = new SaleRepository();
        var p = new Product { Barcode = "STALE-CHECKOUT", Name = "Checkout", Stock = 5, SellPrice = 10_000, CostPrice = 4_000 };
        products.Save(p);
        Sale Make() => new() { Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000,
            Items = { new SaleItem { ProductId = p.Id, Qty = 1, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000 } } };
        foreach (var kind in new[] { "harga", "biaya", "nonaktif" })
        {
            p.SellPrice = kind == "harga" ? 12_000 : 10_000;
            p.CostPrice = kind == "biaya" ? 5_000 : 4_000;
            products.Save(p); products.SetActive(p.Id, kind != "nonaktif");
            var count = sales.GetRecent(1000).Count; var rejected = false;
            try { sales.CreateSale(Make()); } catch (InvalidOperationException) { rejected = true; }
            Check("Checkout memvalidasi ulang " + kind, rejected && products.GetById(p.Id)!.Stock == 5 &&
                sales.GetRecent(1000).Count == count && products.GetBatches(p.Id).Sum(b => b.QtyRemaining) == 5, kind);
        }
        products.SetActive(p.Id, true); p.SellPrice = 10_000; p.CostPrice = 4_000; products.Save(p);
        var overflow = Make(); overflow.Items[0].Qty = long.MaxValue;
        var overflowRejected = false;
        try { sales.CreateSale(overflow); } catch (OverflowException) { overflowRejected = true; }
        Check("Perkalian overflow tidak mengubah stok", overflowRejected && products.GetById(p.Id)!.Stock == 5, "overflow item");
        sales.CreateSale(Make());
        Check("Checkout valid tetap berhasil", products.GetById(p.Id)!.Stock == 4, "fresh checkout");
        var settings = new SettingsRepository();
        var cashier = new CashierViewModel(products, sales, settings,
            new DialogService(new AuthService(settings), new ReceiptService(settings), settings),
            new MemberRepository(), new CashDrawerRepository());
        cashier.CashReceivedText = "1000"; cashier.CashReceivedText = "-100";
        Check("Nominal bayar invalid tidak memakai nilai lama", cashier.CashReceived == 0, "invalid cash received");
        var importFile = Path.Combine(AppPaths.DataDirectory, "invalid-numbers.xlsx");
        using (var book = new XLWorkbook())
        {
            var sheet = book.Worksheets.Add("Produk");
            string[] headers = { "Barcode", "Nama", "HargaJual", "HargaBeli", "Stok" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            for (var i = 2; i <= 4; i++)
            {
                sheet.Cell(i, 1).Value = "INVALID-NUMBER-" + i; sheet.Cell(i, 2).Value = "Angka invalid";
                sheet.Cell(i, 3).Value = i == 2 ? "1,5" : "1000";
                sheet.Cell(i, 4).Value = i == 3 ? "-100" : "500";
                sheet.Cell(i, 5).Value = i == 4 ? "-2" : "1";
            }
            book.SaveAs(importFile);
        }
        var imported = new ExcelService(products).Import(importFile);
        Check("Impor menolak nominal pecahan dan nilai negatif tanpa mengubahnya ke nol", imported.Added == 0 && imported.Skipped == 3,
            $"ditambah={imported.Added} dilewati={imported.Skipped}");
    }

    private static void TestCashInvariants()
    {
        var cash = new CashDrawerRepository(); var shift = cash.Open(100_000, "Uji", "Invariant");
        var duplicate = false;
        try
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO cash_shifts(opened_at,opening_cash,status) VALUES('2001-01-01',0,'Open')";
            cmd.ExecuteNonQuery();
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { duplicate = true; }
        Check("Database melarang dua shift terbuka", duplicate, "unique partial index");
        foreach (var movement in new[] { ("in", -1L), ("out", 1L), ("in", 0L), ("sale", 1L) })
        {
            var rejected = false;
            try { cash.AddMovement(shift.Id, movement.Item1, movement.Item2, "Invalid"); } catch (InvalidOperationException) { rejected = true; }
            Check("Mutasi kas invalid ditolak", rejected && cash.GetExpectedCash(shift.Id) == 100_000, movement.ToString());
        }
        cash.AddMovement(shift.Id, "in", 10_000, "Masuk"); cash.AddMovement(shift.Id, "out", -5_000, "Keluar");
        var closed = cash.Close(shift.Id, 105_000, "Tutup");
        Check("Tutup kas memakai saldo dalam transaksi", closed.ExpectedCash == 105_000 && closed.Difference == 0, "close snapshot");
        var closedRejected = false;
        try { cash.AddMovement(shift.Id, "in", 1_000, "Stale"); } catch (InvalidOperationException) { closedRejected = true; }
        Check("Kas tertutup menolak mutasi", closedRejected && cash.GetExpectedCash(shift.Id) == 105_000, "closed movement");
        var product = new Product { Barcode = "CLOSED-SHIFT", Name = "Shift stale", Stock = 1, SellPrice = 1_000, CostPrice = 500 };
        var products = new ProductRepository(); products.Save(product);
        var saleRejected = false;
        try { new SaleRepository().CreateSale(new Sale { ShiftId = shift.Id, Subtotal = 1_000, Total = 1_000, PaidAmount = 1_000,
            Items = { new SaleItem { ProductId = product.Id, Qty = 1, UnitPrice = 1_000, UnitCost = 500, LineTotal = 1_000 } } }); }
        catch (InvalidOperationException) { saleRejected = true; }
        Check("Checkout shift tertutup rollback stok dan batch", saleRejected && products.GetById(product.Id)!.Stock == 1 &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 1, "closed checkout");
        var huge = cash.Open(long.MaxValue, "Uji", "Overflow");
        var overflowRejected = false;
        try { cash.AddMovement(huge.Id, "in", 1, "Overflow"); } catch (OverflowException) { overflowRejected = true; }
        Check("Overflow saldo kas rollback mutasi", overflowRejected && cash.GetExpectedCash(huge.Id) == long.MaxValue, "cash overflow");
        cash.Close(huge.Id, long.MaxValue, "Selesai");
        using var gate = new System.Threading.ManualResetEventSlim(false);
        var opens = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            gate.Wait();
            try { cash.Open(0, "Serentak", "Uji race"); return true; }
            catch (InvalidOperationException) { return false; }
        })).ToArray();
        gate.Set(); Task.WaitAll(opens);
        Check("Dua permintaan buka kas serentak hanya satu berhasil", opens.Count(t => t.Result) == 1, "race open");
        cash.Close(cash.GetOpenShift()!.Id, 0, "Selesai race");
        var legacyFile = Path.Combine(AppPaths.DataDirectory, "cash-v4.db");
        using (var source = Db.Open())
        using (var target = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacyFile + ";Pooling=False"))
        { target.Open(); source.BackupDatabase(target); }
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacyFile + ";Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = DropSchema6 + "DROP INDEX ux_cash_one_open; PRAGMA user_version=4"; cmd.ExecuteNonQuery();
        }
        var restore = new RestoreService();
        Check("Backup v4 valid lolos migrasi invariant shift", restore.Validate(legacyFile).IsValid, "migration v4");
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacyFile + ";Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO cash_shifts(opened_at,opening_cash,status) VALUES('2001-01-01',0,'Open'),('2001-01-01',0,'Open')";
            cmd.ExecuteNonQuery();
        }
        var legacyHash = UpdateService.ComputeSha256(legacyFile);
        var invalid = restore.Validate(legacyFile);
        Check("Migrasi tidak menutup shift lama ganda secara otomatis", !invalid.IsValid && invalid.Message.Contains("shift") &&
            UpdateService.ComputeSha256(legacyFile) == legacyHash && cash.GetOpenShift() is null, invalid.Message);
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
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER reject_pin_enable BEFORE UPDATE ON settings WHEN NEW.key='pin.enabled' BEGIN SELECT RAISE(ABORT,'injected security failure'); END";
            cmd.ExecuteNonQuery();
        }
        var enrollmentFailed = false;
        var replacementSecret = auth.GenerateTotpSecret();
        try { auth.EnablePin("8888", replacementSecret, TotpService.ComputeCode(replacementSecret,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30)); }
        catch (Microsoft.Data.Sqlite.SqliteException) { enrollmentFailed = true; }
        finally
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TRIGGER reject_pin_enable"; cmd.ExecuteNonQuery();
        }
        Check("Aktivasi PIN gagal mengembalikan seluruh pengaturan keamanan", enrollmentFailed &&
            auth.PinEnabled && auth.VerifyPin("1234") && auth.GetTotpSecret() == secret, "security rollback");

        Check("PIN benar", auth.VerifyPin("1234"), "gagal verifikasi");
        Check("PIN salah", !auth.VerifyPin("9999"), "PIN salah diterima");

        auth.ResetPinWithTotp(code, "5678");
        Check("Reset PIN via TOTP", auth.VerifyPin("5678"), "PIN baru gagal");

        var replayRejected = false;
        try { auth.ResetPinWithTotp(code, "9999"); }
        catch { replayRejected = true; }
        Check("Kode TOTP tidak bisa dipakai ulang", replayRejected, "replay diterima");
    }

    private static void TestTotpLockout(SettingsRepository settings)
    {
        var keys = new[] { "pin.hash", "pin.enabled", "pin.failed_count", "pin.locked_until", "totp.secret",
            "totp.last_step", "totp.failed_count", "totp.locked_until" };
        var original = keys.Select(k => (k, (object)settings.Get(k))).ToArray();
        var auth = new AuthService(settings);
        var secret = auth.GenerateTotpSecret();
        auth.SetTotpSecret(secret);
        settings.SetMany([("totp.failed_count", 0), ("totp.locked_until", "")]);
        for (var i = 0; i < 5; i++) new AuthService(new SettingsRepository()).VerifyTotp("invalid");
        var fresh = new SettingsRepository();
        var reopened = new AuthService(fresh);
        var code = TotpService.ComputeCode(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        Check("TOTP terkunci setelah lima gagal lintas instance", reopened.TotpLockRemainingSeconds() > 0 &&
            fresh.GetLong("totp.failed_count") == 5, "persistent attempts");
        Check("Kode valid dan enrollment ditolak selama TOTP terkunci", !reopened.VerifyTotp(code) &&
            !reopened.ValidateEnrollmentCode(secret, code) && fresh.GetLong("totp.last_step") == 0 &&
            reopened.TotpErrorMessage.Contains("dikunci"), "locked recovery");
        fresh.Set("totp.locked_until", Db.Iso(DateTime.Now.AddSeconds(-1)));
        Check("Jendela percobaan TOTP dimulai ulang setelah lock habis", !reopened.VerifyTotp("invalid") &&
            fresh.GetLong("totp.failed_count") == 1 && reopened.TotpLockRemainingSeconds() == 0, "expired lock");
        Check("TOTP valid menghapus kegagalan", reopened.VerifyTotp(code) && fresh.GetLong("totp.failed_count") == 0,
            "success resets attempts");
        Check("Replay TOTP ditolak lintas instance", !new AuthService(new SettingsRepository()).VerifyTotp(code), "persistent replay");
        fresh.SetMany([("totp.last_step", 0), ("totp.failed_count", 0), ("totp.locked_until", "")]);
        using var gate = new ManualResetEventSlim(false);
        var attempts = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            var concurrent = new AuthService(new SettingsRepository()); gate.Wait(); return concurrent.VerifyTotp(code);
        })).ToArray();
        gate.Set(); Task.WaitAll(attempts);
        Check("Kode TOTP serentak hanya diterima sekali", attempts.Count(t => t.Result) == 1, "atomic consumption");
        fresh.SetMany([("totp.last_step", 0), ("totp.failed_count", 0), ("totp.locked_until", "")]);
        var rejectedPin = false;
        try { reopened.ResetPinWithTotp(code, "12"); } catch (InvalidOperationException) { rejectedPin = true; }
        Check("PIN baru invalid tidak menghabiskan kode TOTP", rejectedPin && fresh.GetLong("totp.last_step") == 0, "validate PIN first");
        using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER reject_totp_pin BEFORE UPDATE ON settings WHEN NEW.key='pin.hash' BEGIN SELECT RAISE(ABORT,'injected reset failure'); END";
            cmd.ExecuteNonQuery();
        }
        var failed = false;
        try { reopened.ResetPinWithTotp(code, "9876"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TRIGGER reject_totp_pin"; cmd.ExecuteNonQuery();
        }
        Check("Kegagalan reset PIN rollback konsumsi kode", failed && new SettingsRepository().GetLong("totp.last_step") == 0,
            "reset rollback");
        reopened.ResetPinWithTotp(code, "9876");
        Check("Kode setelah rollback dapat dipakai untuk reset", reopened.VerifyPin("9876"), "reset retry");
        settings.SetMany(original);
    }

    private static void TestHistoryPaging(SettingsRepository settings)
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "PAGE-TARGET", Name = "Paging Target", Category = "Paging", SellPrice = 10, CostPrice = 5 };
        var other = new Product { Barcode = "PAGE-OTHER", Name = "Paging Other", Stock = 2, SellPrice = 10, CostPrice = 5 };
        products.Save(product); products.Save(other);
        var day = new DateTime(2024, 2, 14);
        using (var conn = Db.Open()) using (var tx = conn.BeginTransaction())
        {
            for (var i = 0; i < 205; i++)
            {
                using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,total,paid_amount,change_amount,payment_method)
                    VALUES($n,$date,10,0,0,10,10,0,'Tunai');
                    INSERT INTO stock_movements(product_id,qty_delta,type,reference,unit_cost,note,created_at)
                    VALUES($pid,1,'adjust','',5,'paging fixture',$date);
                    """;
                cmd.AddParam("$n", "PAGE-" + i.ToString("000")); cmd.AddParam("$date", Db.Iso(day.AddHours(12)));
                cmd.AddParam("$pid", product.Id); cmd.ExecuteNonQuery();
            }
            // More than the former global limit, all belonging to a different product.
            for (var i = 0; i < 301; i++)
            {
                using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO stock_movements(product_id,qty_delta,type,reference,unit_cost,note,created_at) VALUES($pid,1,'adjust','',5,'other fixture',$date)";
                cmd.AddParam("$pid", other.Id); cmd.AddParam("$date", Db.Iso(day)); cmd.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,total,paid_amount,change_amount,payment_method) VALUES('PAGE-LAST-SECOND',$date,0,0,0,0,0,0,'Tunai')";
                cmd.AddParam("$date", Db.Iso(day.AddDays(1).AddMilliseconds(-1))); cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        Check("Riwayat stok memfilter produk sebelum LIMIT", products.GetMovements(100, product.Id).Count == 100 &&
            products.GetMovements(100, product.Id).All(m => m.ProductId == product.Id), "product history beyond global 300");
        var receipt = new ReceiptService(settings);
        var dialogs = new DialogService(new AuthService(settings), receipt, settings);
        var stock = new StockViewModel(products, dialogs) { SearchText = "PAGE-TARGET" };
        stock.SelectedProduct = stock.Products.Single();
        var firstIds = stock.Movements.Select(m => m.Id).ToArray();
        stock.NextMovementCommand.Execute(null);
        Check("Pagination stok tidak berulang", stock.Movements.Count == 100 && !stock.Movements.Any(m => firstIds.Contains(m.Id)), "stock second page");
        stock.NextMovementCommand.Execute(null);
        Check("Halaman terakhir stok lengkap", stock.Movements.Count == 5 && !stock.NextMovementCommand.CanExecute(null), "stock last page");
        stock.PreviousMovementCommand.Execute(null); stock.PreviousMovementCommand.Execute(null);
        Check("Navigasi balik stok stabil", firstIds.SequenceEqual(stock.Movements.Select(m => m.Id)), "stock previous page");
        stock.SelectedProduct = null;
        Check("Hapus pilihan stok mereset pagination", stock.Movements.Count == 0 && !stock.PreviousMovementCommand.CanExecute(null) &&
            !stock.NextMovementCommand.CanExecute(null), "stock selection reset");
        var sales = new SaleRepository();
        var history = new SalesViewModel(sales, receipt, dialogs) { FromDate = day, ToDate = day, Query = "PAGE-" };
        history.Refresh();
        Check("Transaksi pecahan detik terakhir hari masuk filter", history.Sales.Any(x => x.Number == "PAGE-LAST-SECOND"), "exclusive upper date");
        var firstSales = history.Sales.Select(x => x.Id).ToArray();
        var seen = firstSales.ToHashSet();
        history.NextPageCommand.Execute(null);
        Check("Pagination transaksi tidak berulang", history.Sales.Count == 100 && !history.Sales.Any(x => seen.Contains(x.Id)), "sales second page");
        foreach (var sale in history.Sales) seen.Add(sale.Id);
        history.NextPageCommand.Execute(null);
        foreach (var sale in history.Sales) seen.Add(sale.Id);
        Check("Seluruh transaksi dapat ditelusuri", seen.Count == 206 && history.Sales.Count == 6 &&
            !history.NextPageCommand.CanExecute(null), "sales complete");
        history.PreviousPageCommand.Execute(null); history.PreviousPageCommand.Execute(null);
        Check("Navigasi balik transaksi stabil", firstSales.SequenceEqual(history.Sales.Select(x => x.Id)), "sales previous page");
        history.Query = "PAGE-000"; history.Refresh();
        Check("Filter baru mereset pagination transaksi", history.Sales.Count == 1 && !history.PreviousPageCommand.CanExecute(null), "sales filter reset");
        var literal = new Product { Barcode = "LITERAL-%_", Name = "Literal %_ product", SellPrice = 1 };
        products.Save(literal);
        Check("Filter produk SQL memperlakukan wildcard sebagai teks", products.GetAll(query: "%_").Single().Id == literal.Id,
            "literal wildcard filter");
        var productList = new ProductsViewModel(products, new ExcelService(products), dialogs);
        productList.SearchText = "Paging";
        Check("Pencarian kategori/nama produk di SQL", productList.Products.Count == 2, "SQL search");
        for (var i = 0; i < 205; i++) products.Save(new Product { Barcode = "CATALOG-" + i,
            Name = "Catalog Bulk " + i.ToString("000"), Category = "Bulk catalog", SellPrice = 1 });
        productList.SearchText = "Catalog Bulk";
        var productIds = productList.Products.Select(p => p.Id).ToArray();
        productList.NextPageCommand.Execute(null);
        Check("Produk dimuat per halaman tanpa duplikat", productList.Products.Count == 100 &&
            !productList.Products.Any(p => productIds.Contains(p.Id)), "catalog pagination");
        productList.NextPageCommand.Execute(null);
        Check("Halaman terakhir produk dan tombol navigasi benar", productList.Products.Count == 5 &&
            !productList.NextPageCommand.CanExecute(null), "catalog last page");
        productList.PreviousPageCommand.Execute(null); productList.PreviousPageCommand.Execute(null);
        Check("Navigasi balik produk stabil", productIds.SequenceEqual(productList.Products.Select(p => p.Id)), "catalog previous");
        stock.SearchText = "Catalog Bulk"; stock.NextProductCommand.Execute(null); stock.NextProductCommand.Execute(null);
        Check("Daftar stok memakai pagination produk", stock.Products.Count == 5 && !stock.NextProductCommand.CanExecute(null), "stock catalog page");
        productList.SearchText = "PAGE-TARGET";
        Check("Filter produk mereset halaman", productList.Products.Count == 1 &&
            !productList.PreviousPageCommand.CanExecute(null), "catalog filter reset");
        var cashier = new CashierViewModel(products, sales, settings, dialogs, new MemberRepository(), new CashDrawerRepository());
        var scan = new Product { Barcode = "PAGE-SCAN", Name = "Scan immediate", Stock = 2, SellPrice = 10, CostPrice = 5 };
        products.Save(scan);
        cashier.ScanText = scan.Barcode; cashier.SubmitScan();
        Check("Scanner Enter langsung bekerja sebelum debounce", cashier.Items.Single().Product.Id == scan.Id && cashier.ScanText == "", "immediate scanner");
        cashier.ScanText = other.Name; cashier.SubmitScan();
        Check("Pencarian Enter memakai query terkini", cashier.Items.Last().Product.Id == other.Id, "no stale results");
    }

    private static void TestSupportToken(SettingsRepository settings)
    {
        using var rsa = RSA.Create(2048);
        var auth = new AuthService(settings, new SupportTokenService(rsa.ExportSubjectPublicKeyInfoPem()));
        Check("Kunci publik bantuan tersedia", auth.SupportConfigured, "tidak tersedia");

        var request = auth.CreateSupportRequest();
        var requestJson = SupportTokenService.Base64UrlDecode(request);
        using var doc = JsonDocument.Parse(requestJson);
        var installId = doc.RootElement.GetProperty("installId").GetString()!;
        var nonce = doc.RootElement.GetProperty("nonce").GetString()!;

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

    private static void TestResumableRecovery(SettingsRepository settings)
    {
        var keys = new[] { "pin.hash", "pin.enabled", "pin.failed_count", "pin.locked_until", "totp.secret", "totp.last_step",
            "totp.failed_count", "totp.locked_until", "support.nonce", "support.nonce_at", "support.recovery_token", "support.recovery_nonce" };
        var original = keys.Select(k => (k, (object)settings.Get(k))).ToArray();
        using var rsa = RSA.Create(2048);
        var verifier = new SupportTokenService(rsa.ExportSubjectPublicKeyInfoPem());
        var auth = new AuthService(settings, verifier);
        var oldPinHash = settings.PinHash;
        var request = auth.CreateSupportRequest();
        Check("Permintaan bantuan tetap sama setelah dialog dibuka ulang", request == new AuthService(new SettingsRepository(), verifier).CreateSupportRequest(), "stable request");
        using var requestData = JsonDocument.Parse(SupportTokenService.Base64UrlDecode(request));
        var nonce = requestData.RootElement.GetProperty("nonce").GetString()!;
        string Token(long expiry)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { installId = settings.InstallId, nonce, exp = expiry });
            return SupportTokenService.Base64UrlEncode(payload) + "." + SupportTokenService.Base64UrlEncode(
                rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        }
        var token = Token(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds());
        using var gate = new ManualResetEventSlim(false);
        var attempts = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            var concurrent = new AuthService(new SettingsRepository(), verifier); gate.Wait(); return concurrent.ApplySupportToken(token).Success;
        })).ToArray();
        gate.Set(); Task.WaitAll(attempts);
        Check("Token bantuan bersamaan hanya diterima sekali", attempts.Count(t => t.Result) == 1, "atomic nonce consumption");
        var fresh = new SettingsRepository();
        var resumed = new AuthService(fresh, verifier);
        Check("Setup bantuan dapat dilanjutkan setelah restart", resumed.HasPendingSupportRecovery && fresh.PinHash == oldPinHash &&
            fresh.Get("support.recovery_token") != token, "persistent protected recovery");
        var receipt = new ReceiptService(fresh);
        var vm = new SettingsViewModel(fresh, resumed, new BackupService(fresh), new DialogService(resumed, receipt, fresh));
        Check("Pengaturan menyediakan tombol lanjut pemulihan saat PIN aktif", vm.EnablePinCommand.CanExecute(null) &&
            vm.PinSetupLabel.Contains("Lanjutkan"), "resume command");
        var secret = resumed.GenerateTotpSecret();
        var code = TotpService.ComputeCode(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER reject_recovery BEFORE INSERT ON audit_logs WHEN NEW.action='pin.reset.support.completed' BEGIN SELECT RAISE(ABORT,'injected recovery failure'); END";
            cmd.ExecuteNonQuery();
        }
        var failed = false;
        try { resumed.CompleteSupportRecovery("4321", secret, code); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TRIGGER reject_recovery"; cmd.ExecuteNonQuery();
        }
        Check("Setup bantuan gagal mempertahankan PIN dan izin lanjut", failed && resumed.HasPendingSupportRecovery &&
            new SettingsRepository().PinHash == oldPinHash, "recovery rollback");
        resumed.CompleteSupportRecovery("4321", secret, code);
        Check("Setup bantuan selesai mengganti PIN dan menghabiskan izin", resumed.VerifyPin("4321") &&
            resumed.GetTotpSecret() == secret && !resumed.HasPendingSupportRecovery &&
            !resumed.ApplySupportToken(token).Success, "recovery completion");
        var rejected = false;
        try { resumed.CompleteSupportRecovery("9999", secret, code); }
        catch (InvalidOperationException) { rejected = true; }
        Check("Izin setup bantuan tidak dapat dipakai ulang", rejected && resumed.VerifyPin("4321"), "grant replay rejected");
        var expired = Token(DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds());
        fresh.SetMany([("support.recovery_nonce", nonce), ("support.recovery_token", Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(expired), null, DataProtectionScope.CurrentUser)))]);
        rejected = false;
        try { resumed.CompleteSupportRecovery("9999", secret, code); }
        catch (InvalidOperationException) { rejected = true; }
        Check("Izin pemulihan mengikuti kedaluwarsa token asli", !resumed.HasPendingSupportRecovery && rejected && resumed.VerifyPin("4321"), "expired grant");
        settings.SetMany(original);
    }

    private static void TestPurchaseDraftEditing()
    {
        var products = new ProductRepository();
        var suppliers = new SupplierRepository();
        var supplier = new Supplier { Name = "Draf PO Supplier" }; suppliers.Save(supplier);
        var first = new Product { Barcode = "DRAFT-FIRST", Name = "Draf first", SellPrice = 10, CostPrice = 5 };
        var second = new Product { Barcode = "DRAFT-SECOND", Name = "Draf second", SellPrice = 30, CostPrice = 20 };
        products.Save(first); products.Save(second);
        var orders = new PurchaseOrderRepository();
        var dialog = new HeePOS.Views.PurchaseOrderDialog(null, new[] { supplier }, new[] { first, second }, orders);
        var selection = (System.Windows.Controls.ComboBox)dialog.FindName("ProductBox");
        var cost = (System.Windows.Controls.TextBox)dialog.FindName("CostBox");
        var qty = (System.Windows.Controls.TextBox)dialog.FindName("QtyBox");
        var error = (System.Windows.Controls.TextBlock)dialog.FindName("ErrorText");
        var add = (System.Windows.Controls.Button)dialog.FindName("AddLineButton");
        cost.Text = "999"; selection.SelectedItem = second;
        Check("Harga PO mengikuti produk baru yang dipilih", Money.TryParse(cost.Text, out var current) && current == 20 && qty.Text == "1", "cost selection reset");
        qty.Text = "2"; add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check("Tambah baris PO memakai harga produk terpilih", dialog.Lines.Single().UnitCost == 20 && dialog.Lines.Single().Qty == 2, "draft added");
        selection.SelectedItem = second; qty.Text = "1"; cost.Text = "30";
        add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check("Duplikat PO dengan harga berbeda tidak diabaikan diam-diam", dialog.Lines.Single().Qty == 2 &&
            dialog.Lines.Single().UnitCost == 20 && error.Text.Contains("berbeda"), "duplicate price rejected");
        cost.Text = "20"; add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check("Duplikat PO dengan harga sama menjumlahkan qty", dialog.Lines.Single().Qty == 3, "merge quantity");
        var line = dialog.Lines.Single();
        var rejected = false;
        try { line.Qty = -1; } catch (ArgumentOutOfRangeException) { rejected = true; }
        Check("Edit negatif draf tidak mengubah qty lama", rejected && line.Qty == 3, "negative edit");
        rejected = false;
        try { line.UnitCost = long.MaxValue; } catch (OverflowException) { rejected = true; }
        Check("Edit overflow draf tidak mengubah harga lama", rejected && line.UnitCost == 20, "overflow edit");
        dialog.Close();
        var po = new PurchaseOrder { SupplierId = supplier.Id, Items = { new PurchaseOrderItem
            { ProductId = first.Id, Barcode = first.Barcode, Name = first.Name, Qty = 2, UnitCost = 5 } } };
        using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER reject_po BEFORE INSERT ON purchase_order_items BEGIN SELECT RAISE(ABORT,'injected PO failure'); END";
            cmd.ExecuteNonQuery();
        }
        var failed = false;
        try { orders.Save(po); } catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TRIGGER reject_po"; cmd.ExecuteNonQuery();
        }
        Check("PO gagal tidak menerbitkan ID atau nomor yang sudah rollback", failed && po.Id == 0 && string.IsNullOrEmpty(po.Number), "PO object rollback");
        orders.Save(po);
        Check("PO setelah gagal dapat disimpan ulang", po.Id > 0 && orders.GetById(po.Id)!.Items.Count == 1 && po.Total == 10, "PO retry");
        var duplicate = new PurchaseOrder { SupplierId = supplier.Id, Items = { po.Items[0], po.Items[0] } };
        rejected = false;
        try { orders.Save(duplicate); } catch (InvalidOperationException) { rejected = true; }
        Check("Repository menolak produk duplikat dalam PO", rejected && duplicate.Id == 0, "repository duplicate");
        var inactive = new PurchaseOrder { SupplierId = supplier.Id, Items = { new PurchaseOrderItem
            { ProductId = second.Id, Qty = 1, UnitCost = 20 } } };
        products.SetActive(second.Id, false); rejected = false;
        try { orders.Save(inactive); } catch (InvalidOperationException) { rejected = true; }
        Check("Repository menolak produk nonaktif pada draf PO", rejected && inactive.Id == 0, "inactive product");
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private static void TestCancelableImport()
    {
        var products = new ProductRepository();
        var items = Enumerable.Range(0, 60).Select(i => new Product { Barcode = "CANCEL-BATCH-" + i,
            Name = "Cancel batch " + i, Category = "Cancel category", SellPrice = 10, Stock = 2, CostPrice = 5 }).ToArray();
        using var cancellation = new CancellationTokenSource();
        var canceled = false;
        try { products.SaveBatch(items, cancellation.Token, n => { if (n >= 50) cancellation.Cancel(); }); }
        catch (OperationCanceledException) { canceled = true; }
        Check("Batal batch rollback produk, stok dan kategori", canceled && items.All(p => p.Id == 0) &&
            products.GetByBarcode("CANCEL-BATCH-0") is null && !products.GetCategories().Contains("Cancel category"), "batch cancellation rollback");
        products.SaveBatch(items);
        Check("Batch yang dibatalkan dapat dicoba ulang", items.All(p => p.Id > 0) && products.GetBatches(items[0].Id).Sum(b => b.QtyRemaining) == 2,
            "batch retry");
        var path = Path.Combine(AppPaths.DataDirectory, "cancel-import.xlsx");
        ExcelService.WriteTemplate(path);
        using (var book = new XLWorkbook(path))
        {
            var sheet = book.Worksheet(1); sheet.Cell(2, 1).Value = "CANCEL-EXCEL-NEW";
            book.SaveAs(path);
        }
        using var parseCancellation = new CancellationTokenSource();
        canceled = false;
        try { new ExcelService(products).Import(path, parseCancellation.Token, new InlineProgress<OperationProgress>(p =>
            { if (p.Message.StartsWith("Memeriksa")) parseCancellation.Cancel(); })); }
        catch (OperationCanceledException) { canceled = true; }
        Check("Batal parsing Excel tidak menyimpan produk", canceled && products.GetByBarcode("CANCEL-EXCEL-NEW") is null, "parse cancellation");
        using var commitCancellation = new CancellationTokenSource(); canceled = false;
        try { new ExcelService(products).Import(path, commitCancellation.Token, new InlineProgress<OperationProgress>(p =>
            { if (p.Percent is >= 99) commitCancellation.Cancel(); })); }
        catch (OperationCanceledException) { canceled = true; }
        Check("Batal sebelum commit Excel rollback seluruh produk", canceled && products.GetByBarcode("CANCEL-EXCEL-NEW") is null, "commit cancellation");
        var completed = new ExcelService(products).Import(path, progress: new InlineProgress<OperationProgress>(p =>
            { if (p.Percent == 100) throw new OperationCanceledException("late progress cancellation"); }));
        Check("Pembatalan setelah commit tidak menyembunyikan hasil impor", completed.Added == 1 &&
            products.GetByBarcode("CANCEL-EXCEL-NEW") is not null, "commit wins cancellation");
        var uiThread = Environment.CurrentManagedThreadId;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        using var uiPumped = new ManualResetEventSlim(false);
        var worker = HeePOS.Views.BackgroundOperationWindow.Run(null, "Uji Impor Latar", (progress, token) =>
        {
            progress.Report(new OperationProgress("Uji dispatcher", 10));
            dispatcher.BeginInvoke(new Action(() => uiPumped.Set()));
            return (Thread: Environment.CurrentManagedThreadId, Pumped: uiPumped.Wait(TimeSpan.FromSeconds(3)));
        });
        Check("Operasi latar tidak memblokir dispatcher UI", worker.Thread != uiThread && worker.Pumped,
            $"ui={uiThread}, worker={worker.Thread}, pumped={worker.Pumped}");
    }

    private static void TestDocumentNumbersAndZero(SettingsRepository settings)
    {
        var products = new ProductRepository();
        var product = new Product { Barcode = "NUMBER-ZERO", Name = "Number zero policy", Stock = 6, SellPrice = 10, CostPrice = 5 };
        products.Save(product);
        var orders = new PurchaseOrderRepository(); var sales = new SaleRepository();
        var supplier = new Supplier { Name = "Numbering supplier" }; new SupplierRepository().Save(supplier);
        var prefix = $"INV-{DateTime.Now:yyyyMMdd}-";
        void InsertSale(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, string number)
        {
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,total,paid_amount,change_amount,payment_method) VALUES($n,$now,1,0,0,1,1,0,'Tunai')";
            cmd.AddParam("$n", number); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.ExecuteNonQuery();
        }
        using (var conn = Db.Open()) using (var tx = conn.BeginTransaction())
        {
            foreach (var suffix in new[] { "9999", "10000", "00010002", "999999-invalid" }) InsertSale(conn, tx, prefix + suffix);
            Check("Urutan invoice numerik melewati empat digit", sales.NextNumber(conn, tx) == prefix + "10003", "numeric invoice order");
            tx.Commit();
        }
        Sale MakeSale() => new() { Subtotal = 10, Total = 10, PaidAmount = 10, PaymentMethod = "Tunai",
            Items = { new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = 1, UnitPrice = 10, UnitCost = 5, LineTotal = 10 } } };
        var first = sales.CreateSale(MakeSale()); var second = sales.CreateSale(MakeSale());
        Check("Invoice setelah 10000 tetap unik dan bertambah", first.Number == prefix + "10003" && second.Number == prefix + "10004", "invoice sequence");
        using (var conn = Db.Open()) using (var tx = conn.BeginTransaction())
        {
            InsertSale(conn, tx, prefix + long.MaxValue);
            var rejected = false;
            try { sales.NextNumber(conn, tx); } catch (InvalidOperationException) { rejected = true; }
            Check("Nomor harian melampaui batas ditolak tanpa wrap", rejected, "sequence overflow");
            tx.Rollback();
        }
        using (var conn = Db.Open()) using (var tx = conn.BeginTransaction())
        {
            foreach (var suffix in new[] { "9999", "10000" })
            {
                using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO purchase_orders(number,supplier_id,status,order_date,note,total,created_at,updated_at)
                    VALUES($po,$supplier,'Draft',$now,'number fixture',1,$now,$now);
                    INSERT INTO stock_opnames(number,status,note,created_at,completed_at)
                    VALUES($so,'Completed','number fixture',$now,$now);
                    """;
                cmd.AddParam("$po", $"PO-{DateTime.Now:yyyyMMdd}-" + suffix);
                cmd.AddParam("$so", $"SO-{DateTime.Now:yyyyMMdd}-" + suffix);
                cmd.AddParam("$supplier", supplier.Id); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        using var gate = new ManualResetEventSlim(false);
        var concurrent = Enumerable.Range(0, 2).Select(_ => Task.Run(() => { gate.Wait(); return sales.CreateSale(MakeSale()).Number; })).ToArray();
        gate.Set(); Task.WaitAll(concurrent);
        Check("Checkout serentak mendapat nomor invoice unik", concurrent.Select(t => t.Result).Distinct().Count() == 2 &&
            concurrent.Any(t => t.Result == prefix + "10005") && concurrent.Any(t => t.Result == prefix + "10006"), "concurrent numbering");
        var po = new PurchaseOrder { SupplierId = supplier.Id, Items = { new PurchaseOrderItem
            { ProductId = product.Id, Name = product.Name, Barcode = product.Barcode, Qty = 1, UnitCost = 5 } } };
        orders.Save(po);
        Check("Nomor PO melewati 10000", po.Number == $"PO-{DateTime.Now:yyyyMMdd}-10001", po.Number);
        var opnames = new StockOpnameRepository();
        var opnameId = opnames.Commit(new Dictionary<long, long> { [product.Id] = products.GetById(product.Id)!.Stock }, "numeric numbering");
        Check("Nomor opname melewati 10000", opnames.GetById(opnameId)!.Number == $"SO-{DateTime.Now:yyyyMMdd}-10001", "opname numbering");
        var zero = MakeSale(); zero.Total = 0; zero.Items[0].DiscountAmount = 10; zero.Items[0].LineTotal = 0;
        var stock = products.GetById(product.Id)!.Stock;
        var denied = false;
        try { sales.CreateSale(zero); } catch (InvalidOperationException) { denied = true; }
        Check("Transaksi total nol ditolak tanpa mutasi stok/batch", denied && products.GetById(product.Id)!.Stock == stock &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == stock && string.IsNullOrEmpty(zero.Number), "zero sale rollback");
        denied = false;
        try { PaymentSettlement.CalculateChange(0, new[] { new SalePayment { Method = "Tunai", Amount = 1 } }); }
        catch (InvalidOperationException) { denied = true; }
        Check("Settlement menolak pembayaran transaksi nol", denied, "zero settlement");
        var receipt = new ReceiptService(settings); var dialogs = new DialogService(new AuthService(settings), receipt, settings);
        var cashier = new CashierViewModel(products, sales, settings, dialogs, new MemberRepository(), new CashDrawerRepository());
        cashier.AddProduct(products.GetById(product.Id)!); cashier.Items[0].DiscountAmount = 10;
        Check("Aturan total nol konsisten dengan tombol checkout", cashier.Total == 0 && !cashier.CheckoutCommand.CanExecute(null) &&
            !cashier.SplitPaymentCommand.CanExecute(null) && cashier.CheckoutHint.Contains("lebih dari nol"), "zero checkout policy");
    }

    private static void TestReportSnapshotsAndCancellation(SettingsRepository settings)
    {
        // Earlier restore fixtures deliberately use DELETE mode; simulate the real
        // restart before exercising concurrent WAL readers/writers.
        Db.Initialize();
        var reports = new ReportRepository(); var from = DateTime.Today; var to = from;
        var inserted = false;
        var snapshot = reports.LoadSnapshot(from, to, progress: new InlineProgress<OperationProgress>(p =>
        {
            if (p.Percent != 25 || inserted) return;
            inserted = true;
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,total,paid_amount,change_amount,payment_method) VALUES('SNAPSHOT-CONCURRENT',$now,1,0,0,1,1,0,'Tunai')";
            cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.ExecuteNonQuery();
        }));
        Check("Semua bagian laporan memakai snapshot yang sama", inserted && snapshot.Summary.NetSales == snapshot.Daily.Sum(d => d.Total) &&
            reports.GetSummary(from, to).NetSales == snapshot.Summary.NetSales + 1, "consistent read snapshot");
        using var cancellation = new CancellationTokenSource(); var canceled = false;
        try { reports.LoadSnapshot(from, to, cancellation.Token, new InlineProgress<OperationProgress>(p =>
            { if (p.Percent == 50) cancellation.Cancel(); })); }
        catch (OperationCanceledException) { canceled = true; }
        Check("Pemuatan laporan dapat dibatalkan antar query", canceled && Db.CheckIntegrity().Ok, "snapshot cancellation");
        var path = Path.Combine(AppPaths.DataDirectory, "cancel-report.xlsx");
        File.WriteAllText(path, "original report");
        using var exportCancellation = new CancellationTokenSource(); canceled = false;
        try { ReportExcelExporter.Export(path, settings.StoreName, from, to, snapshot.Summary, snapshot.Daily,
            snapshot.TopProducts, snapshot.Payments, exportCancellation.Token, new InlineProgress<OperationProgress>(p =>
                { if (p.Percent == 99) exportCancellation.Cancel(); })); }
        catch (OperationCanceledException) { canceled = true; }
        Check("Ekspor dibatalkan setelah staging menjaga file tujuan lama", canceled && File.ReadAllText(path) == "original report" &&
            Directory.GetFiles(AppPaths.DataDirectory, ".heepos-report-*.xlsx").Length == 0, "export publication cancellation");
        ReportExcelExporter.Export(path, settings.StoreName, from, to, snapshot.Summary, snapshot.Daily, snapshot.TopProducts, snapshot.Payments);
        using var workbook = new XLWorkbook(path);
        Check("Ekspor laporan mengganti tujuan sesudah workbook selesai", workbook.Worksheets.Count == 4 &&
            workbook.Worksheet("Ringkasan").Cell(6, 2).GetValue<long>() == snapshot.Summary.Transactions, "export replacement");
    }

    private static void TestBackgroundBackup(SettingsRepository settings)
    {
        var folder = Path.Combine(AppPaths.DataDirectory, "async-backup");
        settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1), ("backup.last_date", ""),
            ("backup.retention_enabled", false)]);
        using var scheduler = new BackupScheduler(new BackupService(settings), settings);
        var dispatcherThread = Environment.CurrentManagedThreadId;
        var frame = new System.Windows.Threading.DispatcherFrame(); var notifiedOnUi = false;
        scheduler.BackupCompleted += result => { notifiedOnUi = result.Success && Environment.CurrentManagedThreadId == dispatcherThread; frame.Continue = false; };
        var first = scheduler.CheckNowAsync(); var second = scheduler.CheckNowAsync();
        Task.WaitAll(first, second);
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timeout.Tick += (_, _) => frame.Continue = false;
        timeout.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame); timeout.Stop();
        Check("Backup otomatis melapor kembali pada dispatcher UI", first.Result.Success && notifiedOnUi, "background backup event");
        scheduler.RunOnExit();
        Check("Permintaan backup serentak dan keluar tidak menggandakan snapshot", Directory.GetFiles(folder, "pos-*.db").Length == 1 &&
            settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd"), "deduplicated automatic backup");
        Check("Backup otomatis hasil worker tetap valid", new RestoreService().Validate(Directory.GetFiles(folder, "pos-*.db").Single()).IsValid, "valid background backup");
    }

    private static void TestAddSearchButton(SettingsRepository settings)
    {
        var products = new ProductRepository();
        var first = new Product { Barcode = "SCAN-CHOICE-A", Name = "Choice A", Stock = 10, SellPrice = 10, CostPrice = 5 };
        var second = new Product { Barcode = "SCAN-CHOICE-B", Name = "Choice B", Stock = 10, SellPrice = 20, CostPrice = 10 };
        products.Save(first); products.Save(second);
        var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
        var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs, new MemberRepository(), new CashDrawerRepository());
        Check("Tambah tanpa input dinonaktifkan", !cashier.AddProductCommand.CanExecute(null), "empty search button");
        var focused = 0; cashier.FocusScanRequested = () => focused++;
        cashier.ScanText = first.Barcode; cashier.AddProductCommand.Execute(null);
        Check("Tombol Tambah memproses barcode langsung", cashier.Items.Single().Product.Id == first.Id && focused == 1 &&
            cashier.ScanText == "", "button before debounce");
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.ComponentModel.PropertyChangedEventHandler loaded = (_, e) =>
        { if (e.PropertyName == nameof(cashier.ShowSearchResults) && cashier.ShowSearchResults) frame.Continue = false; };
        cashier.PropertyChanged += loaded;
        cashier.ScanText = "SCAN-CHOICE";
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timeout.Tick += (_, _) => frame.Continue = false;
        timeout.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame); timeout.Stop(); cashier.PropertyChanged -= loaded;
        Check("Pencarian memilih hasil pertama secara otomatis", cashier.SearchResults.Count == 2 && cashier.SelectedSearchResult?.Id == first.Id,
            "default search selection");
        cashier.SelectedSearchResult = cashier.SearchResults.Single(p => p.Id == second.Id);
        cashier.AddProductCommand.Execute(null);
        Check("Tombol Tambah menghormati pilihan hasil pencarian", cashier.Items.Last().Product.Id == second.Id && focused == 2,
            "selected result wins");
        cashier.ScanText = first.Barcode; cashier.AddProductCommand.Execute(null);
        Check("Input baru tidak memakai pilihan pencarian lama", cashier.Items.First(i => i.Product.Id == first.Id).Qty == 2 &&
            cashier.Items.First(i => i.Product.Id == second.Id).Qty == 1 && !cashier.AddProductCommand.CanExecute(null), "stale selection cleared");
    }

    private static void TestTransactionalAudit(SettingsRepository settings)
    {
        void Sql(string sql) { using var conn = Db.Open(); using var cmd = conn.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Scalar(string sql) { using var conn = Db.Open(); using var cmd = conn.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        void Rollback(string action, Action operation, Func<bool> unchanged)
        {
            var count = Scalar("SELECT COUNT(*) FROM audit_logs");
            Sql("CREATE TRIGGER reject_transaction_audit BEFORE INSERT ON audit_logs WHEN NEW.action='" + action +
                "' BEGIN SELECT RAISE(ABORT,'audit injected failure'); END");
            var failed = false;
            try { operation(); } catch (Microsoft.Data.Sqlite.SqliteException ex) { failed = ex.Message.Contains("audit injected failure"); }
            finally { Sql("DROP TRIGGER reject_transaction_audit"); }
            Check("Audit gagal rollback " + action, failed && unchanged() && Scalar("SELECT COUNT(*) FROM audit_logs") == count, action);
        }
        var products = new ProductRepository(); var sales = new SaleRepository(); var cash = new CashDrawerRepository();
        var members = new MemberRepository(); var suppliers = new SupplierRepository(); var orders = new PurchaseOrderRepository();
        var product = new Product { Barcode = "AUDIT-PRODUCT", Name = "Audit product", Stock = 20, SellPrice = 10, CostPrice = 5 };
        products.Save(product);
        var member = new Member { Name = "Audit member", Points = 20 }; members.Save(member);
        var supplier = new Supplier { Name = "Audit supplier" }; suppliers.Save(supplier);
        var rejectedProduct = new Product { Barcode = "AUDIT-REJECT", Name = "Rejected", Stock = 2, SellPrice = 10, Category = "Rejected category" };
        Rollback("product.add", () => products.Save(rejectedProduct), () => rejectedProduct.Id == 0 &&
            products.GetByBarcode(rejectedProduct.Barcode) is null && !products.GetCategories().Contains("Rejected category"));
        product.SellPrice = 12;
        Rollback("product.update", () => products.Save(product), () => products.GetById(product.Id)!.SellPrice == 10);
        product.SellPrice = 10;
        var rejectedMember = new Member { Name = "Audit rejected member" };
        Rollback("member.add", () => members.Save(rejectedMember), () => rejectedMember.Id == 0 && string.IsNullOrEmpty(rejectedMember.Code));
        var rejectedSupplier = new Supplier { Name = "Audit rejected supplier" };
        Rollback("supplier.add", () => suppliers.Save(rejectedSupplier), () => rejectedSupplier.Id == 0);
        Rollback("product.active", () => products.SetActive(product.Id, false), () => products.GetById(product.Id)!.IsActive);
        Rollback("member.active", () => members.SetActive(member.Id, false), () => members.GetById(member.Id)!.IsActive);
        Rollback("supplier.active", () => suppliers.SetActive(supplier.Id, false), () => suppliers.GetById(supplier.Id)!.IsActive);
        Rollback("stock.in", () => products.StockIn(product.Id, 3, 8, "", null, "audit fail"), () =>
            products.GetById(product.Id)!.Stock == 20 && products.GetById(product.Id)!.CostPrice == 5 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 20);
        Rollback("stock.adjust", () => products.AdjustStock(product.Id, -3, "audit fail"), () =>
            products.GetById(product.Id)!.Stock == 20 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 20);
        var batch = new[] { new Product { Barcode = "AUDIT-BATCH", Name = "Audit batch", Stock = 2, SellPrice = 10 } };
        Rollback("product.import", () => products.SaveBatch(batch), () => batch[0].Id == 0 && products.GetByBarcode(batch[0].Barcode) is null);
        var shift = cash.Open(200, "Audit owner", "");
        Rollback("cash.in", () => cash.AddMovement(shift.Id, "in", 20, "audit fail"), () => cash.GetExpectedCash(shift.Id) == 200);
        Sale SaleFixture() => new() { Subtotal = 20, Total = 20, PaidAmount = 20, MemberId = member.Id,
            MemberName = member.Name, PointsEarned = 1, ShiftId = shift.Id, PaymentMethod = "Tunai", Items = {
                new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                    Qty = 2, UnitPrice = 10, UnitCost = 5, LineTotal = 20 } } };
        var rejectedSale = SaleFixture();
        Rollback("sale.completed", () => sales.CreateSale(rejectedSale), () => rejectedSale.Id == 0 && rejectedSale.Items.All(i => i.Id == 0) &&
            products.GetById(product.Id)!.Stock == 20 && members.GetById(member.Id)!.Points == 20 && cash.GetExpectedCash(shift.Id) == 200);
        var sale = sales.CreateSale(SaleFixture());
        var quantity = new Dictionary<long, long> { [sale.Items[0].Id] = 1 };
        Rollback("sale.return", () => sales.CreateReturn(sale.Id, quantity, true, "audit fail"), () =>
            sales.GetSale(sale.Id)!.Items[0].ReturnedQty == 0 && products.GetById(product.Id)!.Stock == 18 &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 18 && cash.GetExpectedCash(shift.Id) == 220 && members.GetById(member.Id)!.Points == 21);
        Rollback("sale.void", () => sales.VoidSale(sale.Id, "audit fail"), () => sales.GetSale(sale.Id)!.Status == "Completed" &&
            products.GetById(product.Id)!.Stock == 18 && cash.GetExpectedCash(shift.Id) == 220 && members.GetById(member.Id)!.Points == 21);
        sales.CreateReturn(sale.Id, quantity, true, "audit success");
        Check("Audit sukses tersimpan bersama penjualan dan retur", settings.GetAuditLogs().Any(a => a.Action == "sale.completed" && a.Detail.Contains(sale.Number)) &&
            settings.GetAuditLogs().Any(a => a.Action == "sale.return" && a.Detail.Contains(sale.Number)), "successful audit");
        var po = new PurchaseOrder { SupplierId = supplier.Id, Items = { new PurchaseOrderItem { ProductId = product.Id,
            Name = product.Name, Barcode = product.Barcode, Qty = 2, UnitCost = 6 } } };
        Rollback("po.add", () => orders.Save(po), () => po.Id == 0 && string.IsNullOrEmpty(po.Number));
        orders.Save(po);
        Rollback("po.status", () => orders.SetStatus(po.Id, "Ordered"), () => orders.GetById(po.Id)!.Status == "Draft");
        var stockBeforeReceive = products.GetById(product.Id)!.Stock;
        Rollback("po.receive", () => orders.Receive(po.Id), () => orders.GetById(po.Id)!.Status == "Draft" &&
            orders.GetById(po.Id)!.Items.All(i => i.ReceivedQty == 0) && products.GetById(product.Id)!.Stock == stockBeforeReceive &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == stockBeforeReceive);
        var opnameCount = Scalar("SELECT COUNT(*) FROM stock_opnames");
        Rollback("opname.commit", () => new StockOpnameRepository().Commit(new Dictionary<long, long> { [product.Id] = 30 }, "audit fail"), () =>
            Scalar("SELECT COUNT(*) FROM stock_opnames") == opnameCount && products.GetById(product.Id)!.Stock == stockBeforeReceive &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == stockBeforeReceive);
        Rollback("cash.close", () => cash.Close(shift.Id, 210, "audit fail"), () => cash.GetOpenShift()?.Id == shift.Id);
        cash.Close(shift.Id, cash.GetExpectedCash(shift.Id), "audit success");
        var shifts = Scalar("SELECT COUNT(*) FROM cash_shifts");
        Rollback("cash.open", () => cash.Open(20, "Audit owner", "audit fail"), () => cash.GetOpenShift() is null && Scalar("SELECT COUNT(*) FROM cash_shifts") == shifts);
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

    private static void TestRestoreValidation(string temp)
    {
        var original = Path.Combine(temp, "restore-valid-source.db");
        using (var source = Db.Open())
        using (var destination = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = original, Pooling = false }.ToString()))
        {
            destination.Open();
            source.BackupDatabase(destination);
        }
        string Candidate(string name, string sql)
        {
            var file = Path.Combine(temp, name + ".db");
            File.Copy(original, file);
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = file, Pooling = false, ForeignKeys = false }.ToString());
            conn.Open();
            using var cmd = conn.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
            return file;
        }
        var service = new RestoreService();
        var old = Candidate("restore-v2", DropSchema6 + "DROP TABLE sale_item_batches; DROP TABLE member_sale_reversals; DROP INDEX ux_cash_one_open; PRAGMA user_version=2");
        var before = UpdateService.ComputeSha256(old);
        var validation = service.Validate(old);
        Check("Backup v2 dimigrasi pada salinan tanpa mengubah sumber", validation.IsValid &&
            validation.SchemaVersion == 2 && UpdateService.ComputeSha256(old) == before, validation.Message);
        foreach (var pair in new[] {
            ("missing-table", "DROP TABLE member_sale_reversals"),
            ("missing-column", "ALTER TABLE products DROP COLUMN min_stock"),
            ("missing-unique", "DROP INDEX ix_suppliers_name"),
            ("orphan", "UPDATE sale_items SET sale_id=-999 WHERE id=(SELECT MIN(id) FROM sale_items)"),
            ("future-schema", "PRAGMA user_version=999"),
            ("unsafe-trigger", "CREATE TRIGGER unexpected AFTER UPDATE ON settings BEGIN DELETE FROM products; END"),
            ("wrong-version", "PRAGMA user_version=1") })
        {
            var candidate = Candidate(pair.Item1, pair.Item2);
            var activeHash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
            var rejected = service.Validate(candidate);
            var result = service.Restore(candidate);
            Check("Backup tidak kompatibel ditolak sebelum data aktif berubah: " + pair.Item1,
                !rejected.IsValid && !result.Success &&
                UpdateService.ComputeSha256(AppPaths.DatabasePath) == activeHash, rejected.Message);
        }
        var minimal = Path.Combine(temp, "minimal-fake.db");
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + minimal))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE products(id INTEGER); CREATE TABLE sales(created_at TEXT); CREATE TABLE sale_items(id INTEGER); CREATE TABLE settings(key TEXT,value TEXT); PRAGMA user_version=3";
            cmd.ExecuteNonQuery();
        }
        Check("Empat tabel saja bukan backup valid", !service.Validate(minimal).IsValid, "backup minimal");
        var migratedRestore = service.Restore(old);
        Check("Restore v2 memasang salinan yang sudah dimigrasi", migratedRestore.Success &&
            Db.GetSchemaVersion() == Db.CurrentSchemaVersion && UpdateService.ComputeSha256(old) == before,
            migratedRestore.Message);
    }

    private static void TestAtomicRestore(string temp)
    {
        var sourceFile = Path.Combine(temp, "restore-valid-source.db");
        var service = new RestoreService();
        using (var connection = Db.Open())
        {
            var result = service.Restore(sourceFile);
            Check("Restore ditolak ketika koneksi aplikasi terbuka", !result.Success &&
                result.Message.Contains("sedang dipakai"), result.Message);
        }
        using (var lockedFile = new FileStream(AppPaths.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var hash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
            var result = service.Restore(sourceFile);
            Check("File terkunci menggagalkan restore tanpa menghapus database", !result.Success &&
                File.Exists(AppPaths.DatabasePath) && UpdateService.ComputeSha256(AppPaths.DatabasePath) == hash, result.Message);
        }
        var childInfo = new System.Diagnostics.ProcessStartInfo("pwsh")
        { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        childInfo.ArgumentList.Add("-NoProfile"); childInfo.ArgumentList.Add("-Command");
        var lockPath = Path.Combine(AppPaths.DataDirectory, "database-access.lock").Replace("'", "''");
        childInfo.ArgumentList.Add("$handle=[IO.FileStream]::new('" + lockPath +
            "',[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None); [Console]::WriteLine('ready'); [Console]::ReadLine() | Out-Null; $handle.Dispose()");
        using (var child = System.Diagnostics.Process.Start(childInfo)!)
        {
            try
            {
                var ready = child.StandardOutput.ReadLineAsync();
                if (!ready.Wait(TimeSpan.FromSeconds(15)) || ready.Result != "ready")
                    throw new InvalidOperationException("Proses pengunci uji tidak siap.");
                var blocked = false;
                try { using var connection = Db.Open(); } catch (InvalidOperationException) { blocked = true; }
                Check("Proses lain mengunci akses database dan restore", blocked && !service.Restore(sourceFile).Success, "lease lintas proses");
            }
            finally
            {
                child.StandardInput.WriteLine("stop");
                if (!child.WaitForExit(5000)) { child.Kill(); child.WaitForExit(); }
            }
        }
        var products = new ProductRepository();
        var marker = new Product { Barcode = "ATOMIC-RESTORE", Name = "Marker atomik", SellPrice = 1_000, Stock = 1 };
        products.Save(marker);
        var restored = service.Restore(sourceFile);
        Check("Restore atomik memasang backup dan menyimpan database lama", restored.Success &&
            products.GetByBarcode(marker.Barcode) is null &&
            service.Validate(Path.Combine(restored.BackupFolder, "pos.db")).IsValid, restored.Message);
        using var old = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(restored.BackupFolder, "pos.db"), Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        old.Open(); using var cmd = old.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM products WHERE barcode='ATOMIC-RESTORE'";
        Check("Backup atomik mempertahankan data tepat sebelum restore", Convert.ToInt64(cmd.ExecuteScalar()) == 1, "marker lama");
        Check("File staging dibersihkan", Directory.GetFiles(AppPaths.DataDirectory, "restore-*.tmp").Length == 0, "staging");
        var infoPath = Path.Combine(AppPaths.DataDirectory, "restore-info.txt");
        var savedInfo = Path.Combine(temp, "restore-info-saved.txt");
        File.Move(infoPath, savedInfo);
        Directory.CreateDirectory(infoPath);
        try
        {
            var result = service.Restore(sourceFile);
            Check("Gagal menulis metadata setelah commit tidak membatalkan restore", result.Success &&
                Db.CheckIntegrity().Ok, result.Message);
        }
        finally
        {
            Directory.Delete(infoPath);
            File.Move(savedInfo, infoPath);
        }
    }

    private static void TestInstallerRestoreCommand(string temp)
    {
        var source = Path.Combine(temp, "backup dengan spasi.db");
        File.Copy(Path.Combine(temp, "restore-valid-source.db"), source);
        var report = Path.Combine(temp, "hasil restore.txt");
        var hash = UpdateService.ComputeSha256(source);
        Check("Perintah installer memvalidasi backup dengan spasi", RestoreCommand.Run(new[] {
            "validate", source, AppPaths.DataDirectory, report }) == 0 && File.ReadAllText(report).Contains("valid") &&
            UpdateService.ComputeSha256(source) == hash, "validate CLI");
        var activeHash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
        Check("Perintah installer menolak input tidak valid", RestoreCommand.Run(new[] {
            "restore", Path.Combine(temp, "missing-table.db"), AppPaths.DataDirectory, report }) == 1 &&
            UpdateService.ComputeSha256(AppPaths.DatabasePath) == activeHash, File.ReadAllText(report));
        Check("Perintah installer memakai restore atomik yang sama", RestoreCommand.Run(new[] {
            "restore", source, AppPaths.DataDirectory, report }) == 0 && Db.CheckIntegrity().Ok &&
            File.ReadAllText(report).Contains("Cadangan data lama:"), "restore CLI");
        Check("Argumen CLI salah ditolak", RestoreCommand.Run(new[] { "restore" }) == 2 &&
            RestoreCommand.Run(new[] { "validate", "relative.db", AppPaths.DataDirectory, report }) == 2, "argumen CLI");
    }

    private static void TestRestoreRequiresRestart(string temp)
    {
        var result = new RestoreService().Restore(Path.Combine(temp, "restore-valid-source.db"), stopDatabaseAccess: true);
        var blocked = false;
        try { using var connection = Db.Open(); } catch (InvalidOperationException) { blocked = true; }
        Check("Restore UI menghentikan akses database sampai restart", result.Success && blocked && DatabaseAccess.RestartRequired,
            result.Message);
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

    private static void TestCategoryAndIndividualSettingsAudit(SettingsRepository settings)
    {
        void Sql(string sql) { using var conn = Db.Open(); using var cmd = conn.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count() { using var conn = Db.Open(); using var cmd = conn.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM audit_logs"; return Convert.ToInt64(cmd.ExecuteScalar()); }
        void Reject(string action, Action operation, Func<bool> unchanged)
        {
            var count = Count();
            Sql("CREATE TRIGGER reject_new_audit BEFORE INSERT ON audit_logs WHEN NEW.action='" + action + "' BEGIN SELECT RAISE(ABORT,'new audit failure'); END");
            var failed = false;
            try { operation(); } catch (Microsoft.Data.Sqlite.SqliteException ex) { failed = ex.Message.Contains("new audit failure"); }
            finally { Sql("DROP TRIGGER reject_new_audit"); }
            Check("Audit baru rollback " + action, failed && unchanged() && Count() == count, action);
        }
        var products = new ProductRepository();
        const string original = "Audit kategori awal", renamed = "AUDIT KATEGORI BARU";
        products.AddCategory(original);
        var product = new Product { Barcode = "CATEGORY-AUDIT", Name = "Category audit", Category = original, SellPrice = 10, Stock = 2 };
        products.Save(product);
        Reject("category.add", () => products.AddCategory("Category add rejected"), () => !products.GetCategories().Contains("Category add rejected"));
        Reject("category.rename", () => products.RenameCategory(original, renamed), () => products.GetById(product.Id)!.Category == original &&
            products.GetCategories().Contains(original) && !products.GetCategories().Contains(renamed));
        products.AddCategory("Category delete rejected");
        Reject("category.delete", () => products.DeleteCategory("Category delete rejected"), () => products.GetCategories().Contains("Category delete rejected"));
        var automatic = new Product { Barcode = "CATEGORY-AUTO-REJECT", Name = "Auto category", Category = "Auto rejected category", SellPrice = 10, Stock = 3 };
        Reject("category.add", () => products.Save(automatic), () => automatic.Id == 0 && products.GetByBarcode(automatic.Barcode) is null &&
            !products.GetCategories().Contains(automatic.Category));
        var batch = new[] { new Product { Barcode = "CATEGORY-BATCH-REJECT", Name = "Batch category", Category = "Batch rejected category", SellPrice = 10, Stock = 2 } };
        Reject("category.add", () => products.SaveBatch(batch), () => batch[0].Id == 0 && products.GetByBarcode(batch[0].Barcode) is null &&
            !products.GetCategories().Contains(batch[0].Category));
        products.RenameCategory(original, renamed);
        Check("Rename kategori sukses memperbarui produk dan audit", products.GetById(product.Id)!.Category == renamed &&
            settings.GetAuditLogs().Any(a => a.Action == "category.rename" && a.Detail.Contains(renamed)), "category rename commit");
        var denied = false; var before = Count();
        try { products.DeleteCategory(renamed); } catch (InvalidOperationException) { denied = true; }
        Check("Kategori terpakai tidak dihapus atau diaudit sebagai sukses", denied && products.GetCategories().Contains(renamed) && Count() == before, "used category");
        products.DeleteCategory("Category delete rejected");
        Check("Delete kategori sukses tercatat", settings.GetAuditLogs().Any(a => a.Action == "category.delete" && a.Detail.Contains("Category delete rejected")), "category delete audit");
        before = Count(); products.EnsureCategory(renamed);
        Check("Ensure kategori yang sudah ada tidak membuat audit palsu", Count() == before, "category no-op");
        denied = false;
        try { products.AddCategory(renamed.ToLowerInvariant()); } catch (InvalidOperationException) { denied = true; }
        Check("Tambah kategori duplikat menolak beda kapitalisasi", denied && Count() == before, "category duplicate");

        var oldLogo = settings.ReceiptLogoPath; var oldUpdate = settings.UpdateSourceFolder;
        var oldHash = settings.PinHash; var oldCheck = settings.UpdateLastCheck;
        try
        {
            before = Count(); settings.ReceiptLogoPath = "C:/QA/private-logo-value.png";
            var entry = settings.GetAuditLogs().First();
            Check("Settings individual diaudit tanpa nilainya", Count() == before + 1 && entry.Action == "settings.saved" &&
                entry.Detail.Contains("receipt.logo_path") && !entry.Detail.Contains("private-logo-value"), "individual config audit");
            before = Count(); settings.ReceiptLogoPath = settings.ReceiptLogoPath;
            Check("Settings identik tidak membuat audit otomatis baru", Count() == before, "settings no-op");
            Reject("settings.saved", () => settings.ReceiptLogoPath = "C:/QA/rejected-logo.png", () => settings.ReceiptLogoPath == "C:/QA/private-logo-value.png" &&
                new SettingsRepository().ReceiptLogoPath == "C:/QA/private-logo-value.png");
            before = Count();
            settings.SetMany([("receipt.logo_path", "C:/QA/batch-private.png"), ("update.source", "C:/QA/updates-private")]);
            entry = settings.GetAuditLogs().First();
            Check("Batch settings otomatis menghasilkan satu audit nama key", Count() == before + 1 && entry.Detail.Contains("receipt.logo_path") &&
                entry.Detail.Contains("update.source") && !entry.Detail.Contains("batch-private") && !entry.Detail.Contains("updates-private"), "batch config audit");
            var folder = settings.BackupFolder;
            var utc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            settings.SetMany([("backup.last_date", DateTime.Today.ToString("yyyy-MM-dd")), ("backup.last_snapshot_utc", utc), ("backup.last_folder", folder)]);
            Reject("settings.saved", () => settings.BackupFolder = Path.Combine(folder, "rejected-folder"), () =>
                settings.BackupFolder == folder && settings.Get("backup.last_snapshot_utc") == utc && new SettingsRepository().Get("backup.last_snapshot_utc") == utc);
            before = Count(); settings.PinHash = "synthetic-sensitive-value"; settings.UpdateLastCheck = "status-only";
            Check("Secret dan metadata operasional tidak masuk audit konfigurasi", Count() == before &&
                !settings.GetAuditLogs(10000).Any(a => a.Detail.Contains("synthetic-sensitive-value")), "secret exclusion");
            foreach (var invalid in new[] { "0", "14", "1441", "-15", "bad", "9223372036854775807" })
            {
                denied = false;
                try { settings.Set("backup.interval_minutes", invalid); } catch (InvalidOperationException) { denied = true; }
                Check("Interval konfigurasi invalid ditolak: " + invalid, denied, "interval validation");
            }
        }
        finally
        {
            settings.SetMany([("receipt.logo_path", oldLogo), ("update.source", oldUpdate), ("pin.hash", oldHash), ("update.last_check", oldCheck)]);
        }
    }

    private sealed class BackupTestClock(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static void TestBackupIntervals(SettingsRepository settings)
    {
        var keys = new[] { "backup.folder", "backup.quota_gb", "backup.retention_enabled", "backup.retention_days", "backup.interval_minutes",
            "backup.last_date", "backup.last_snapshot_utc", "backup.last_folder" };
        var snapshot = settings.GetSnapshot(refresh: true);
        var original = keys.Select(k => (k, (object)(snapshot.TryGetValue(k, out var value) ? value : k == "backup.interval_minutes" ? "1440" : ""))).ToArray();
        var folder = Path.Combine(AppPaths.DataDirectory, "interval-backup");
        var secondFolder = Path.Combine(AppPaths.DataDirectory, "interval-backup-new");
        var clock = new BackupTestClock(new DateTimeOffset(2026, 11, 9, 8, 0, 0, TimeSpan.Zero));
        try
        {
            settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1), ("backup.retention_enabled", false), ("backup.interval_minutes", 60)]);
            var service = new BackupService(settings, clock);
            var first = service.RunScheduledBackupIfNeeded();
            Check("Jadwal baru membuat baseline snapshot UTC", first.Success && first.Performed &&
                DateTimeOffset.Parse(settings.Get("backup.last_snapshot_utc"), CultureInfo.InvariantCulture) == clock.Now, first.Message);
            Check("Jadwal tidak menggandakan backup sebelum interval", !service.RunScheduledBackupIfNeeded().Performed, "skip within interval");
            clock.Now += TimeSpan.FromMinutes(60) - TimeSpan.FromSeconds(1);
            Check("Backup belum due satu detik sebelum interval", !service.RunScheduledBackupIfNeeded().Performed, "interval lower bound");
            clock.Now += TimeSpan.FromSeconds(1);
            Check("Backup due tepat pada batas interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "interval boundary");
            var reopened = new BackupService(new SettingsRepository(), clock);
            Check("Restart membaca waktu snapshot yang persisten", !reopened.RunScheduledBackupIfNeeded().Performed, "persistent schedule");
            clock.Now += TimeSpan.FromMinutes(60);
            var concurrentServices = new[] { new BackupService(new SettingsRepository(), clock), new BackupService(new SettingsRepository(), clock) };
            using (var gate = new ManualResetEventSlim(false))
            {
                var requests = concurrentServices.Select(svc => Task.Run(() => { gate.Wait(); return svc.RunScheduledBackupIfNeeded(); })).ToArray();
                var countBefore = Directory.GetFiles(folder, "pos-*.db").Length;
                gate.Set(); Task.WaitAll(requests);
                Check("Dua service dengan cache lama hanya membuat satu snapshot due", requests.All(t => t.Result.Success) &&
                    requests.Count(t => t.Result.Performed) == 1 && Directory.GetFiles(folder, "pos-*.db").Length == countBefore + 1, "fresh persisted deduplication");
            }
            new SettingsRepository().BackupIntervalMinutes = 15;
            clock.Now += TimeSpan.FromMinutes(15);
            Check("Perubahan interval dari instance lain langsung terbaca", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                settings.BackupIntervalMinutes == 15, "refreshed schedule settings");
            clock.Now += TimeSpan.FromMinutes(5); var manual = service.BackupNow();
            Check("Backup manual menetapkan baseline interval baru", manual.Success && !service.RunScheduledBackupIfNeeded().Performed, manual.Message);
            clock.Now += TimeSpan.FromMinutes(15);
            Check("Interval pendek dapat membuat lebih dari satu backup sehari", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(folder, "pos-*.db").Length >= 4, "multiple daily snapshots");
            new SettingsRepository().BackupFolder = secondFolder;
            var reset = new SettingsRepository();
            Check("Folder baru menghapus penanda jadwal lama secara atomik", reset.Get("backup.last_snapshot_utc") == "" && reset.BackupLastDate == "", "folder schedule reset");
            Check("Folder baru segera mendapat snapshot tanpa menunggu interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(secondFolder, "pos-*.db").Length == 1, "new folder baseline");
            clock.Now += TimeSpan.FromMinutes(15);
            using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE settings SET value='invalid' WHERE key='backup.interval_minutes'"; cmd.ExecuteNonQuery();
            }
            var stamp = settings.Get("backup.last_snapshot_utc"); var invalid = service.RunScheduledBackupIfNeeded();
            Check("Jadwal korup gagal jelas tanpa menggeser timestamp", !invalid.Success && invalid.Message.Contains("Interval") &&
                settings.Get("backup.last_snapshot_utc") == stamp, invalid.Message);
            settings.BackupIntervalMinutes = 15;
            Check("Perbaikan konfigurasi mencoba ulang jadwal yang sudah due", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "retry due snapshot");
            clock.Now += TimeSpan.FromMinutes(15);
            var priorStamp = settings.Get("backup.last_snapshot_utc");
            var priorCount = Directory.GetFiles(secondFolder, "pos-*.db").Length;
            using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "CREATE TRIGGER unsupported_backup_trigger AFTER INSERT ON audit_logs BEGIN SELECT 1; END"; cmd.ExecuteNonQuery();
            }
            BackupResult invalidSnapshot;
            try { invalidSnapshot = service.RunScheduledBackupIfNeeded(); }
            finally
            {
                using var conn = Db.Open(); using var cmd = conn.CreateCommand();
                cmd.CommandText = "DROP TRIGGER unsupported_backup_trigger"; cmd.ExecuteNonQuery();
            }
            Check("Snapshot gagal validasi tidak menggeser jadwal sukses", !invalidSnapshot.Success && settings.Get("backup.last_snapshot_utc") == priorStamp &&
                Directory.GetFiles(secondFolder, "pos-*.db").Length == priorCount, "snapshot failure keeps schedule");
            Check("Snapshot gagal dapat dicoba ulang tanpa menunggu interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(secondFolder, "*.partial-*").Length == 0, "validation retry");
            var blockedPath = Path.Combine(AppPaths.DataDirectory, "backup-path-is-file"); File.WriteAllText(blockedPath, "not a folder");
            settings.BackupFolder = blockedPath;
            var failed = service.RunScheduledBackupIfNeeded();
            Check("Backup gagal tidak ditandai sudah berhasil", !failed.Success && settings.Get("backup.last_snapshot_utc") == "", failed.Message);
            settings.BackupFolder = secondFolder;
            Check("Folder diperbaiki dapat dicoba ulang langsung", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "folder retry");
            clock.Now -= TimeSpan.FromHours(1);
            Check("Jam mundur tidak menunda backup tanpa batas", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "clock rollback");
            settings.Set("backup.last_snapshot_utc", "malformed");
            Check("Timestamp rusak membuat baseline aman yang baru", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "invalid timestamp");

            clock.Now += TimeSpan.FromMinutes(15);
            var beforeExit = Directory.GetFiles(secondFolder, "pos-*.db").Length;
            using (var exitScheduler = new BackupScheduler(service, settings)) exitScheduler.RunOnExit();
            Check("Keluar aplikasi memeriksa interval meski sudah backup pada hari yang sama", Directory.GetFiles(secondFolder, "pos-*.db").Length == beforeExit + 1,
                "exit interval schedule");

            var legacy = new Dictionary<string, string> { ["backup.folder"] = folder,
                ["backup.last_date"] = clock.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            Check("Data lama tetap memakai harian sebelum baseline presisi", !BackupSchedule.IsDue(legacy, clock.Now, TimeZoneInfo.Utc) &&
                BackupSchedule.IsDue(legacy, clock.Now.AddDays(1), TimeZoneInfo.Utc), "legacy date compatibility");
            legacy["backup.interval_minutes"] = "15";
            Check("Interval pendek pada data lama meminta baseline segera", BackupSchedule.IsDue(legacy, clock.Now, TimeZoneInfo.Utc), "legacy shorter interval");
            legacy.Remove("backup.interval_minutes"); legacy["backup.last_snapshot_utc"] = clock.Now.ToString("O", CultureInfo.InvariantCulture);
            legacy["backup.last_folder"] = folder.ToUpperInvariant() + Path.DirectorySeparatorChar;
            Check("Default 24 jam memakai UTC dan normalisasi folder", !BackupSchedule.IsDue(legacy, clock.Now.AddHours(24).AddSeconds(-1), TimeZoneInfo.Utc) &&
                BackupSchedule.IsDue(legacy, clock.Now.AddHours(24), TimeZoneInfo.Utc), "24-hour rolling schedule");
            Check("Backup jadwal interval tetap lolos validasi restore", new RestoreService().Validate(Directory.GetFiles(secondFolder, "pos-*.db").Last()).IsValid,
                "valid scheduled backup");
        }
        finally
        {
            settings.SetMany(original.Where(v => v.k is not ("backup.last_date" or "backup.last_snapshot_utc" or "backup.last_folder")).ToArray());
            settings.SetMany(original.Where(v => v.k is "backup.last_date" or "backup.last_snapshot_utc" or "backup.last_folder").ToArray());
        }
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
        using var signingKey = RSA.Create(2048);
        var folder = Path.Combine(temp, "update-src");
        Directory.CreateDirectory(folder);
        var currentVersion = Version.Parse(AppInfo.Version);
        var nextVersion = new Version(currentVersion.Major, currentVersion.Minor, currentVersion.Build + 1).ToString();
        var installer = Path.Combine(folder, $"HeePOS-Setup-{nextVersion}.exe");
        File.WriteAllBytes(installer, new byte[] { 1, 2, 3, 4, 5 });
        var sha = UpdateService.ComputeSha256(installer);

        void WriteManifest(string version, string hash, string? fileName = null)
        {
            File.WriteAllText(Path.Combine(folder, "update.json"), JsonSerializer.Serialize(new
            {
                version,
                file = fileName ?? Path.GetFileName(installer),
                sha256 = hash,
                notes = "Catatan pembaruan uji"
            }));
            File.WriteAllText(Path.Combine(folder, "update.json.sig"), Convert.ToBase64String(signingKey.SignData(
                File.ReadAllBytes(Path.Combine(folder, "update.json")), HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
        }

        var service = new UpdateService(settings, signingKey.ExportSubjectPublicKeyInfoPem());
        WriteManifest(nextVersion, sha);
        var available = service.Check(folder);
        Check("Pembaruan baru terdeteksi", available.Success && available.Available, available.Message);
        Check("Versi pembaruan terbaca", available.NewVersion == nextVersion, available.NewVersion);
        Check("Lokasi installer pembaruan",
            string.Equals(available.InstallerPath, Path.GetFullPath(installer), StringComparison.OrdinalIgnoreCase),
            available.InstallerPath);
        Check("Checksum pembaruan tersimpan", available.Sha256 == sha, available.Sha256);

        WriteManifest(AppInfo.Version, sha);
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
            script.Contains(installer) && script.Contains("Wait-Process -Id") &&
            !script.Contains("Start-Sleep -Seconds 4"), "skrip tidak lengkap");

        var empty = service.Check(Path.Combine(temp, "folder-tidak-ada"));
        Check("Folder pembaruan hilang ditolak", !empty.Success, empty.Message);
        WriteManifest(nextVersion, sha);
        var staged = service.StageVerifiedPackage(available);
        Check("Salinan paket bertanda tangan diverifikasi sebelum pemasangan", UpdateService.ComputeSha256(staged) == sha, staged);
        File.Delete(staged); Directory.Delete(Path.GetDirectoryName(staged)!);
        File.WriteAllBytes(installer, new byte[] { 9, 8, 7 });
        var changedRejected = false;
        try { service.StageVerifiedPackage(available); } catch (InvalidOperationException) { changedRejected = true; }
        Check("Paket berubah setelah pemeriksaan ditolak", changedRejected, "staging berubah");
        File.WriteAllBytes(installer, new byte[] { 1, 2, 3, 4, 5 });
        File.Delete(Path.Combine(folder, "update.json.sig"));
        Check("Manifest tanpa tanda tangan ditolak", !service.Check(folder).Success, "unsigned");
        WriteManifest(nextVersion, sha);
        File.AppendAllText(Path.Combine(folder, "update.json"), " ");
        Check("Manifest berubah ditolak", !service.Check(folder).Success, "tampered");
        WriteManifest(nextVersion, sha);
        Check("Kunci pengujian tidak dipercaya aplikasi produksi", !new UpdateService(settings).Check(folder).Success, "wrong key");
        foreach (var file in new[] { "../update-src-evil/setup.exe", "..\\setup.exe", @"C:\setup.exe", "setup.exe:payload", "sub/setup.exe" })
        {
            WriteManifest(nextVersion, sha, file);
            Check("Path installer keluar folder ditolak", !service.Check(folder).Success, file);
        }
        WriteManifest(nextVersion, "");
        Check("Checksum tetap wajib walaupun manifest ditandatangani", !service.Check(folder).Success, "missing hash");
        var forgedRejected = false;
        try { service.StageVerifiedPackage(new UpdateCheckResult { Success = true, Available = true, InstallerPath = installer,
            NewVersion = nextVersion, Sha256 = sha }); } catch (Exception) { forgedRejected = true; }
        Check("Hasil pemeriksaan palsu tidak melewati verifikasi staging", forgedRejected, "forged result");
    }

    private static void TestChangelog()
    {
        Check("Versi aplikasi terpusat", AppInfo.Version == typeof(AppInfo).Assembly.GetName().Version!.ToString(3), AppInfo.Version);
        var changelog = AppInfo.GetChangelog();
        Check("Changelog terbaca", changelog.Contains("Riwayat Perubahan") && changelog.Contains($"## [{AppInfo.Version}]"),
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
                UnitCost = products.GetById(l.Product.Id)!.CostPrice,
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

    private static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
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
