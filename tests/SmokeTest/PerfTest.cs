using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;

namespace SmokeTest;

/// <summary>
/// Uji beban opsional untuk data besar. Dijalankan terpisah dari tes fungsional:
/// SmokeTest.exe --perf [jumlahProduk] [jumlahTransaksi]
/// </summary>
internal static class PerfTest
{
    private static int _failures;

    public static int Run(string dataDir, int productCount, int saleCount)
    {
        Console.WriteLine($"Uji beban: {productCount:N0} produk, {saleCount:N0} transaksi");
        Console.WriteLine("Folder data: " + dataDir);
        Console.WriteLine();

        Db.Initialize();
        var settings = new SettingsRepository();
        settings.StoreName = "Toko Uji Beban";
        settings.BackupFolder = Path.Combine(dataDir, "backup");
        settings.BackupQuotaGb = 5;

        var excelPath = Path.Combine(dataDir, "produk-besar.xlsx");
        Console.WriteLine("Membuat file Excel...");
        var writeExcel = Measure(() => WriteProductsExcel(excelPath, productCount));
        Report("Buat Excel", writeExcel, 30_000);
        Console.WriteLine($"      ukuran file: {FormatSize(new FileInfo(excelPath).Length)}");

        var excel = new ExcelService(new ProductRepository());
        var import = Measure(() => excel.Import(excelPath));
        Report("Impor Excel produk baru", import, 30_000);
        Check("Semua produk baru masuk", import.Result.Added == productCount,
            $"added={import.Result.Added} skipped={import.Result.Skipped} errors={import.Result.Errors.Count}");

        var update = Measure(() => excel.Import(excelPath));
        Report("Impor ulang (perbarui produk)", update, 30_000);
        Check("Semua produk diperbarui", update.Result.Updated == productCount,
            $"updated={update.Result.Updated} skipped={update.Result.Skipped}");

        var products = new ProductRepository();
        var totalProducts = Convert.ToInt32(Scalar("SELECT COUNT(*) FROM products"));
        Check("Jumlah produk di database", totalProducts == productCount, totalProducts.ToString("N0"));

        var all = Measure(() => products.GetAll());
        Report("Muat semua produk", all, 2_000);
        Check("Semua produk termuat", all.Result.Count == productCount, all.Result.Count.ToString("N0"));

        var catalogPage = Measure(() => products.GetAll(limit: 101, offset: productCount / 2));
        Report("Halaman katalog tengah", catalogPage, 1_000);
        Check("Katalog dibatasi per halaman", catalogPage.Result.Count == Math.Min(101, productCount - productCount / 2),
            catalogPage.Result.Count.ToString());
        var catalogSearch = Measure(() => products.GetAll(query: "Produk Uji " + (productCount / 2).ToString("00000"), limit: 101));
        Report("Filter SQL katalog", catalogSearch, 1_000);
        Check("Filter katalog menemukan produk", catalogSearch.Result.Count > 0, catalogSearch.Result.Count.ToString());

        var searchEmpty = Measure(() => products.Search("", 40));
        Report("Cari produk (kosong)", searchEmpty, 1_000);
        var searchTerm = Measure(() => products.Search("Produk Uji " + (productCount / 2).ToString("00000"), 40));
        Report("Cari produk (kata kunci)", searchTerm, 1_000);
        Check("Pencarian menemukan produk", searchTerm.Result.Count > 0, searchTerm.Result.Count.ToString());

        Console.WriteLine();
        Console.WriteLine("Menyiapkan transaksi besar...");
        var seed = Measure(() => SeedSales(saleCount, Math.Min(1_000, productCount)));
        Report("Buat transaksi langsung ke DB", seed, 180_000);
        var totalSales = Convert.ToInt32(Scalar("SELECT COUNT(*) FROM sales"));
        Check("Jumlah transaksi di database", totalSales == saleCount, totalSales.ToString("N0"));
        Console.WriteLine($"      ukuran database: {FormatSize(new FileInfo(AppPaths.DatabasePath).Length)}");

        Console.WriteLine();
        Console.WriteLine("Mengukur laporan dan riwayat...");
        var reports = new ReportRepository();
        var sales = new SaleRepository();
        var today = DateTime.Today;
        var from30 = today.AddDays(-29);
        var from365 = today.AddDays(-364);

        var summary30 = Measure(() => reports.GetSummary(from30, today));
        Report("Ringkasan laporan 30 hari", summary30, 2_000);
        Check("Ringkasan 30 hari terbaca", summary30.Result.Transactions > 0,
            summary30.Result.Transactions.ToString("N0"));

        var summary365 = Measure(() => reports.GetSummary(from365, today));
        Report("Ringkasan laporan 365 hari", summary365, 3_000);
        Check("Ringkasan 365 hari terbaca", summary365.Result.Transactions > 0,
            summary365.Result.Transactions.ToString("N0"));

        var daily = Measure(() => reports.GetDaily(from365, today));
        Report("Laporan harian 365 hari", daily, 2_000);
        Check("Laporan harian terisi", daily.Result.Count > 0, daily.Result.Count.ToString("N0"));

        var top = Measure(() => reports.GetTopProducts(from365, today));
        Report("Produk terlaris 365 hari", top, 2_000);
        Check("Produk terlaris terisi", top.Result.Count > 0, top.Result.Count.ToString("N0"));

        var payments = Measure(() => reports.GetPayments(from365, today));
        Report("Metode pembayaran 365 hari", payments, 1_000);
        Check("Metode pembayaran terisi", payments.Result.Count > 0, payments.Result.Count.ToString("N0"));

        var snapshot = Measure(() => reports.LoadSnapshot(from365, today));
        Report("Snapshot laporan lengkap 365 hari", snapshot, 5_000);
        Check("Snapshot ringkasan konsisten dengan harian", snapshot.Result.Summary.NetSales == snapshot.Result.Daily.Sum(d => d.Total), "snapshot reconciliation");
        var export = Measure(() => ReportExcelExporter.Export(Path.Combine(dataDir, "laporan-snapshot.xlsx"), settings.StoreName,
            snapshot.Result.From, snapshot.Result.To, snapshot.Result.Summary, snapshot.Result.Daily,
            snapshot.Result.TopProducts, snapshot.Result.Payments));
        Report("Ekspor Excel snapshot", export, 30_000);

        var history = Measure(() => sales.GetSales(from30, today));
        Report("Riwayat transaksi 30 hari", history, 2_000);
        Check("Riwayat transaksi terisi", history.Result.Count > 0, history.Result.Count.ToString("N0"));

        var firstPage = Measure(() => sales.GetSales(from365, today, limit: 101));
        Report("Halaman pertama transaksi", firstPage, 1_000);
        var nextPage = Measure(() => sales.GetSales(from365, today, limit: 101, beforeId: firstPage.Result.Last().Id));
        Report("Halaman berikutnya transaksi", nextPage, 1_000);
        Check("Halaman transaksi tanpa duplikat", !nextPage.Result.Any(x => firstPage.Result.Any(y => x.Id == y.Id)), "keyset paging");

        var historySearch = Measure(() => sales.GetSales(from365, today, "00001"));
        Report("Cari riwayat (kata kunci jarang)", historySearch, 5_000);

        var recent = Measure(() => sales.GetRecent(100));
        Report("Transaksi terbaru", recent, 1_000);
        Check("Transaksi terbaru terisi", recent.Result.Count == 100, recent.Result.Count.ToString("N0"));

        Console.WriteLine();
        Console.WriteLine("Mengukur backup dan validasi restore...");
        var backup = Measure(() => new BackupService(settings).BackupNow());
        Report("Backup database besar", backup, 60_000);
        Check("Backup besar berhasil", backup.Result.Success, backup.Result.Message);

        var backupFile = Directory.Exists(settings.BackupFolder)
            ? Directory.GetFiles(settings.BackupFolder, "pos-*.db").OrderByDescending(f => f).FirstOrDefault()
            : null;
        Check("File backup besar ada", backupFile is not null, "tidak ada");
        if (backupFile is not null)
        {
            Console.WriteLine($"      ukuran backup: {FormatSize(new FileInfo(backupFile).Length)}");
            var validation = Measure(() => new RestoreService().Validate(backupFile));
            Report("Validasi backup besar", validation, 30_000);
            Check("Backup besar valid", validation.Result.IsValid, validation.Result.Message);
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "SEMUA UJI BEBAN LULUS" : $"{_failures} UJI BEBAN GAGAL");
        return _failures == 0 ? 0 : 1;
    }

    private static void WriteProductsExcel(string path, int count)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Produk");
        string[] headers =
        {
            "Barcode", "Nama", "Kategori", "Satuan", "HargaBeli", "HargaJual",
            "Stok", "StokMinimum", "LacakKadaluwarsa"
        };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];

        string[] categories = { "Makanan", "Minuman", "Perawatan", "Rumah Tangga", "Snack", "Bayi", "Kebersihan", "Lainnya" };
        string[] units = { "pcs", "botol", "bungkus" };

        for (var i = 1; i <= count; i++)
        {
            var row = i + 1;
            var sell = 2_000 + (i % 50) * 100;
            sheet.Cell(row, 1).Value = "8999" + i.ToString("000000000");
            sheet.Cell(row, 2).Value = "Produk Uji " + i.ToString("00000");
            sheet.Cell(row, 3).Value = categories[i % categories.Length];
            sheet.Cell(row, 4).Value = units[i % units.Length];
            sheet.Cell(row, 5).Value = sell * 7 / 10;
            sheet.Cell(row, 6).Value = sell;
            sheet.Cell(row, 7).Value = 20 + i % 100;
            sheet.Cell(row, 8).Value = 5;
            sheet.Cell(row, 9).Value = i % 7 == 0 ? "Ya" : "Tidak";
        }

        workbook.SaveAs(path);
    }

    private static void SeedSales(int count, int productCount)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();

        using var sale = conn.CreateCommand();
        sale.Transaction = tx;
        sale.CommandText = """
            INSERT INTO sales(number, created_at, subtotal, item_discount_total, transaction_discount,
                discount_label, tax_rate, tax_included, tax_amount, total, paid_amount, change_amount,
                payment_method, payment_detail, cost_total, status, note)
            VALUES($number, $created, $subtotal, 0, 0, '', '0', 0, 0, $total, $total, 0,
                $method, '', $cost, 'Completed', '')
            """;
        var pNumber = sale.Parameters.Add("$number", SqliteType.Text);
        var pCreated = sale.Parameters.Add("$created", SqliteType.Text);
        var pSubtotal = sale.Parameters.Add("$subtotal", SqliteType.Integer);
        var pTotal = sale.Parameters.Add("$total", SqliteType.Integer);
        var pMethod = sale.Parameters.Add("$method", SqliteType.Text);
        var pCost = sale.Parameters.Add("$cost", SqliteType.Integer);

        using var item = conn.CreateCommand();
        item.Transaction = tx;
        item.CommandText = """
            INSERT INTO sale_items(sale_id, product_id, barcode, name, qty, unit_price, unit_cost,
                discount_amount, line_total, returned_qty)
            VALUES($sale, $product, $barcode, $name, $qty, $price, $cost, 0, $total, 0)
            """;
        var pSaleId = item.Parameters.Add("$sale", SqliteType.Integer);
        var pProduct = item.Parameters.Add("$product", SqliteType.Integer);
        var pBarcode = item.Parameters.Add("$barcode", SqliteType.Text);
        var pName = item.Parameters.Add("$name", SqliteType.Text);
        var pQty = item.Parameters.Add("$qty", SqliteType.Integer);
        var pPrice = item.Parameters.Add("$price", SqliteType.Integer);
        var pItemCost = item.Parameters.Add("$cost", SqliteType.Integer);
        var pLineTotal = item.Parameters.Add("$total", SqliteType.Integer);

        using var payment = conn.CreateCommand();
        payment.Transaction = tx;
        payment.CommandText = """
            INSERT INTO sale_payments(sale_id, method, amount, detail) VALUES($sale, $method, $amount, '')
            """;
        var pPaySale = payment.Parameters.Add("$sale", SqliteType.Integer);
        var pPayMethod = payment.Parameters.Add("$method", SqliteType.Text);
        var pPayAmount = payment.Parameters.Add("$amount", SqliteType.Integer);

        using var lastId = conn.CreateCommand();
        lastId.Transaction = tx;
        lastId.CommandText = "SELECT last_insert_rowid()";

        var random = new Random(20261107);
        var today = DateTime.Today;
        string[] methods = { "Tunai", "QRIS", "Transfer" };

        for (var i = 0; i < count; i++)
        {
            var lines = 2 + random.Next(2); // 2-3 barang
            var subtotal = 0L;
            var cost = 0L;
            var date = today.AddDays(-(i % 365))
                .AddHours(8 + i % 12)
                .AddMinutes((i * 7) % 60);
            var method = methods[i % methods.Length];

            var lineData = new (long ProductId, long Price, long Qty, long LineTotal)[lines];
            for (var line = 0; line < lines; line++)
            {
                var productId = 1 + random.Next(productCount);
                var price = 2_000L + productId % 50 * 100;
                var qty = 1 + random.Next(3);
                var lineTotal = price * qty;
                lineData[line] = (productId, price, qty, lineTotal);
                subtotal += lineTotal;
                cost += price * 7 / 10 * qty;
            }

            pNumber.Value = "PRF-" + i.ToString("00000000");
            pCreated.Value = Db.Iso(date);
            pSubtotal.Value = subtotal;
            pTotal.Value = subtotal;
            pMethod.Value = method;
            pCost.Value = cost;

            sale.ExecuteNonQuery();
            var saleId = Convert.ToInt64(lastId.ExecuteScalar());

            foreach (var line in lineData)
            {
                pSaleId.Value = saleId;
                pProduct.Value = line.ProductId;
                pBarcode.Value = "8999" + line.ProductId.ToString("000000000");
                pName.Value = "Produk Uji " + line.ProductId.ToString("00000");
                pQty.Value = line.Qty;
                pPrice.Value = line.Price;
                pItemCost.Value = line.Price * 7 / 10;
                pLineTotal.Value = line.LineTotal;
                item.ExecuteNonQuery();
            }

            pPaySale.Value = saleId;
            pPayMethod.Value = method;
            pPayAmount.Value = subtotal;
            payment.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static long Scalar(string sql)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static (T Result, long ElapsedMs) Measure<T>(Func<T> action)
    {
        var watch = Stopwatch.StartNew();
        var result = action();
        watch.Stop();
        return (result, watch.ElapsedMilliseconds);
    }

    private static (object? Result, long ElapsedMs) Measure(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        return (null, watch.ElapsedMilliseconds);
    }

    private static void Report(string name, (object? Result, long ElapsedMs) measurement, long limitMs)
    {
        var elapsed = measurement.ElapsedMs;
        var status = elapsed <= limitMs ? "PASS" : "FAIL";
        if (elapsed > limitMs) _failures++;
        Console.WriteLine($"{status}  {name}: {elapsed:N0} ms (batas {limitMs:N0} ms)");
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (!ok)
        {
            _failures++;
            Console.WriteLine($"FAIL  {name} -> {detail}");
        }
        else
        {
            Console.WriteLine($"PASS  {name}");
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return value.ToString("N1", CultureInfo.InvariantCulture) + " " + units[index];
    }
}
