using System.IO;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

public sealed class ImportResult
{
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Notes { get; } = new();
}

public sealed class ExcelService
{
    private readonly ProductRepository _products;

    public ExcelService(ProductRepository products) => _products = products;

    public static void WriteTemplate(string path)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Produk");
        string[] headers =
        {
            "Barcode", "Nama", "Kategori", "Satuan", "HargaBeli", "HargaJual",
            "Stok", "StokMinimum", "LacakKadaluwarsa", "PLU"
        };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = sheet.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        sheet.Cell(2, 1).Value = "8991002101234";
        sheet.Cell(2, 2).Value = "Contoh Produk";
        sheet.Cell(2, 3).Value = "Makanan";
        sheet.Cell(2, 4).Value = "pcs";
        sheet.Cell(2, 5).Value = 3000;
        sheet.Cell(2, 6).Value = 4000;
        sheet.Cell(2, 7).Value = 20;
        sheet.Cell(2, 8).Value = 5;
        sheet.Cell(2, 9).Value = "Tidak";
        sheet.Cell(2, 10).Value = "000123";

        sheet.Cell(4, 1).Value = "# Catatan:";
        sheet.Cell(4, 1).Style.Font.Bold = true;
        sheet.Cell(5, 1).Value = "# Baris contoh boleh dihapus. Baris berawalan # diabaikan.";
        sheet.Cell(6, 1).Value = "# Stok hanya dipakai untuk produk baru; produk lama tidak diubah stoknya.";
        sheet.Columns().AdjustToContents();
        sheet.Column(1).Width = 18;
        sheet.Column(2).Width = 30;
        workbook.SaveAs(path);
    }

    public ImportResult Import(string path, CancellationToken cancellationToken = default,
        IProgress<OperationProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress("Membaca file Excel..."));
        var result = new ImportResult();
        using var workbook = new XLWorkbook(path);
        cancellationToken.ThrowIfCancellationRequested();
        var sheet = workbook.Worksheets.FirstOrDefault()
                    ?? throw new InvalidOperationException("File Excel tidak memiliki worksheet.");

        var headerRow = sheet.Row(1);
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var key = Normalize(cell.GetString());
            if (key.Length > 0) headers[key] = cell.Address.ColumnNumber;
        }

        if (!headers.ContainsKey("barcode") || !headers.ContainsKey("nama") || !headers.ContainsKey("hargajual"))
            throw new InvalidOperationException("Kolom wajib tidak ditemukan: Barcode, Nama, HargaJual.");

        int Col(string name) => headers.TryGetValue(name, out var index) ? index : -1;
        var barcodeCol = Col("barcode");
        var nameCol = Col("nama");
        var categoryCol = Col("kategori");
        var unitCol = Col("satuan");
        var costCol = Col("hargabeli");
        var sellCol = Col("hargajual");
        var stockCol = Col("stok");
        var minCol = Col("stokminimum");
        var expiryCol = Col("lacakkadaluwarsa");
        var pluCol = Col("plu");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPlu = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;

        // Muat sekali agar impor ribuan baris tidak melakukan satu query per baris.
        var existingByBarcode = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        foreach (var product in _products.GetAll(includeInactive: true))
            existingByBarcode[product.Barcode] = product;
        // PLU is unique in the database; catch clashes with existing products per row instead of
        // letting the whole batch fail on the constraint.
        var pluOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var product in existingByBarcode.Values)
            if (!string.IsNullOrWhiteSpace(product.ScalePlu)) pluOwner[product.ScalePlu.Trim()] = product.Barcode;
        var toSave = new List<Product>();

        for (var row = 2; row <= lastRow; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row % 50 == 0 || row == 2 || row == lastRow)
                progress?.Report(new OperationProgress($"Memeriksa baris {row:N0} dari {lastRow:N0}...",
                    (int)((long)row * 50 / Math.Max(1, lastRow))));
            var barcode = sheet.Cell(row, barcodeCol).GetString().Trim();
            var name = sheet.Cell(row, nameCol).GetString().Trim();
            if (barcode.Length == 0 && name.Length == 0) continue;
            if (barcode.StartsWith("#") || name.StartsWith("#")) continue;

            if (barcode.Length == 0)
            {
                result.Errors.Add($"Baris {row}: barcode kosong.");
                result.Skipped++;
                continue;
            }

            if (!seen.Add(barcode))
            {
                result.Errors.Add($"Baris {row}: barcode {barcode} ganda di file.");
                result.Skipped++;
                continue;
            }

            if (name.Length == 0)
            {
                result.Errors.Add($"Baris {row}: nama produk kosong.");
                result.Skipped++;
                continue;
            }

            if (!TryMoney(sheet, row, sellCol, out var sellPrice) || sellPrice <= 0)
            {
                result.Errors.Add($"Baris {row}: harga jual tidak valid.");
                result.Skipped++;
                continue;
            }

            TryMoney(sheet, row, costCol, out var costPrice);
            bool HasValue(int col) => col > 0 && !string.IsNullOrWhiteSpace(sheet.Cell(row, col).GetString());
            if ((HasValue(costCol) && !TryMoney(sheet, row, costCol, out costPrice)) ||
                (HasValue(stockCol) && !TryWhole(sheet, row, stockCol, out _)) ||
                (HasValue(minCol) && !TryWhole(sheet, row, minCol, out _)))
            {
                result.Errors.Add($"Baris {row}: harga beli, stok, atau stok minimum tidak valid.");
                result.Skipped++;
                continue;
            }
            var stock = TryWhole(sheet, row, stockCol, out var s) ? s : 0;
            var minStock = TryWhole(sheet, row, minCol, out var m) ? m : 0;
            var trackExpiry = expiryCol > 0 && IsYes(sheet.Cell(row, expiryCol).GetString());
            var scalePlu = pluCol > 0 ? sheet.Cell(row, pluCol).GetString().Trim() : "";
            if (scalePlu.Length > 0 && (scalePlu.Length > 20 || !scalePlu.All(char.IsDigit)))
            {
                result.Errors.Add($"Baris {row}: PLU timbangan harus 1-20 digit angka.");
                result.Skipped++;
                continue;
            }
            if (scalePlu.Length > 0 && pluOwner.TryGetValue(scalePlu, out var owner) &&
                !string.Equals(owner, barcode, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add($"Baris {row}: PLU timbangan {scalePlu} sudah dipakai produk lain ({owner}).");
                result.Skipped++;
                continue;
            }

            if (scalePlu.Length > 0 && !seenPlu.Add(scalePlu))
            {
                result.Errors.Add($"Baris {row}: PLU timbangan {scalePlu} ganda di file.");
                result.Skipped++;
                continue;
            }

            if (existingByBarcode.TryGetValue(barcode, out var existing))
            {
                if (pluCol > 0 && !string.IsNullOrWhiteSpace(existing.ScalePlu)) pluOwner.Remove(existing.ScalePlu.Trim());
                existing.Name = name;
                existing.Category = categoryCol > 0 ? sheet.Cell(row, categoryCol).GetString().Trim() : existing.Category;
                // The base unit of an existing product is locked once it has stock or history
                // (database trigger); changing it here would abort the whole import.
                var fileUnit = unitCol > 0 ? sheet.Cell(row, unitCol).GetString().Trim() : "";
                if (fileUnit.Length > 0 && !string.Equals(fileUnit, existing.Unit, StringComparison.Ordinal))
                    result.Notes.Add($"Baris {row}: satuan dasar produk lama tidak diubah dari file ({existing.Unit}). " +
                                     "Tambahkan satuan konversi di editor produk.");
                if (costPrice > 0) existing.CostPrice = costPrice;
                existing.SellPrice = sellPrice;
                if (minCol > 0 && !string.IsNullOrWhiteSpace(sheet.Cell(row, minCol).GetString()))
                    existing.MinStock = minStock;
                if (expiryCol > 0 && !string.IsNullOrWhiteSpace(sheet.Cell(row, expiryCol).GetString()))
                    existing.TrackExpiry = trackExpiry;
                if (pluCol > 0)
                {
                    existing.ScalePlu = scalePlu;
                    if (scalePlu.Length > 0) pluOwner[scalePlu] = barcode;
                }
                toSave.Add(existing);
                result.Updated++;
            }
            else
            {
                var product = new Product
                {
                    Barcode = barcode,
                    Name = name,
                    Category = categoryCol > 0 ? sheet.Cell(row, categoryCol).GetString().Trim() : "",
                    Unit = unitCol > 0 && sheet.Cell(row, unitCol).GetString().Trim().Length > 0
                        ? sheet.Cell(row, unitCol).GetString().Trim()
                        : "pcs",
                    CostPrice = costPrice,
                    SellPrice = sellPrice,
                    Stock = Math.Max(0, stock),
                    MinStock = Math.Max(0, minStock),
                    TrackExpiry = trackExpiry,
                    ScalePlu = scalePlu
                };
                existingByBarcode[barcode] = product;
                if (scalePlu.Length > 0) pluOwner[scalePlu] = barcode;
                toSave.Add(product);
                result.Added++;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress("Menyimpan produk...", 50));
        _products.SaveBatch(toSave, cancellationToken, count =>
            progress?.Report(new OperationProgress($"Menyimpan produk {count:N0} dari {toSave.Count:N0}...",
                50 + (int)((long)count * 49 / Math.Max(1, toSave.Count)))),
            $"{Path.GetFileName(path)}: {result.Added:N0} ditambah, {result.Updated:N0} diperbarui, {result.Skipped:N0} dilewati.");
        // After commit, report success even if cancellation arrives during cleanup.
        try { progress?.Report(new OperationProgress("Impor selesai.", 100)); }
        catch (Exception ex) { AppLog.Error("import", "Impor tersimpan; pelaporan progres akhir gagal", ex); }

        if (result.Added > 0 || result.Updated > 0)
            result.Notes.Add("Produk lama hanya diperbarui data utamanya; stok tidak diubah dari file.");
        if (result.Added > 0)
            result.Notes.Add("Untuk produk baru, tanggal kedaluwarsa perlu dicatat lewat menu Stok Masuk.");

        return result;
    }

    private static bool TryMoney(IXLWorksheet sheet, int row, int col, out long value)
    {
        value = 0;
        if (col <= 0) return false;
        var text = sheet.Cell(row, col).GetString().Trim();
        return Money.TryParse(text, out value);
    }

    private static bool TryWhole(IXLWorksheet sheet, int row, int col, out long value)
    {
        value = 0;
        if (col <= 0) return false;
        var text = sheet.Cell(row, col).GetString().Trim();
        return Money.TryParse(text, out value);
    }

    private static bool IsYes(string text)
    {
        text = text.Trim().ToLowerInvariant();
        return text is "ya" or "y" or "1" or "true" or "yes";
    }

    private static string Normalize(string header)
    {
        var chars = header.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit);
        return new string(chars.ToArray());
    }
}
