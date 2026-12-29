using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ExcelServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(TestBootstrap.DataDirectory, "excel-" + Guid.NewGuid().ToString("N"));
    private readonly ProductRepository _products = new();
    private readonly ExcelService _excel;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    public ExcelServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _excel = new ExcelService(_products);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Code(string suffix) => $"XL-{_tag}-{suffix}";

    private string Workbook(string[] headers, params object?[][] rows)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".xlsx");
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Produk");
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } value) sheet.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(value);
        workbook.SaveAs(path);
        return path;
    }

    private static readonly string[] Standard =
        ["Barcode", "Nama", "Kategori", "Satuan", "HargaBeli", "HargaJual", "Stok", "StokMinimum", "LacakKadaluwarsa", "PLU"];

    [Fact]
    public void Template_has_expected_headers_example_and_notes_and_imports_cleanly()
    {
        var path = Path.Combine(_dir, "template.xlsx");
        ExcelService.WriteTemplate(path);

        using (var workbook = new XLWorkbook(path))
        {
            var sheet = workbook.Worksheet("Produk");
            Assert.Equal(Standard, Standard.Select((_, i) => sheet.Cell(1, i + 1).GetString()).ToArray());
            Assert.Equal("8991002101234", sheet.Cell(2, 1).GetString());
            Assert.StartsWith("#", sheet.Cell(4, 1).GetString());
        }

        using (var workbook = new XLWorkbook(path))
        {
            workbook.Worksheet("Produk").Cell(2, 10).Value = "7" + DateTime.UtcNow.Ticks; // example PLU may be taken by other data
            workbook.Save();
        }

        var result = _excel.Import(path);
        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Added + result.Updated); // example row; '#' note rows are ignored
        Assert.Equal(0, result.Skipped);
    }

    [Fact]
    public void Missing_required_columns_are_rejected_before_touching_data()
    {
        var path = Workbook(["Barcode", "Nama"], [Code("a"), "Tanpa harga"]);
        var error = Assert.Throws<InvalidOperationException>(() => _excel.Import(path));
        Assert.Contains("Kolom wajib", error.Message);
        Assert.Null(_products.GetByBarcode(Code("a"), includeInactive: true));
    }

    [Fact]
    public void Headers_are_matched_ignoring_case_spaces_and_symbols_and_extra_columns_are_ignored()
    {
        var path = Workbook(["BARCODE", "nama produk", "harga_jual", "Catatan Bebas"],
            [Code("h"), "Nama bebas", 2500, "diabaikan"]);
        // "nama produk" normalises to "namaproduk", which is not "nama": required column missing.
        Assert.Throws<InvalidOperationException>(() => _excel.Import(path));

        var ok = Workbook(["BARCODE", "Nama", "Harga Jual", "Catatan Bebas"],
            [Code("h"), "Nama bebas", 2500, "diabaikan"]);
        var result = _excel.Import(ok);
        Assert.Equal(1, result.Added);
        var product = _products.GetByBarcode(Code("h"))!;
        Assert.Equal(2_500, product.SellPrice);
        Assert.Equal("pcs", product.Unit); // default unit
    }

    [Fact]
    public void Valid_new_rows_are_created_with_all_fields()
    {
        var path = Workbook(Standard,
            [Code("n"), "Susu UHT", "Minuman", "dus", 3_000, 4_000, 20, 5, "Ya", null]);
        var result = _excel.Import(path);
        Assert.Equal(1, result.Added);

        var product = _products.GetByBarcode(Code("n"))!;
        Assert.Equal("Susu UHT", product.Name);
        Assert.Equal("Minuman", product.Category);
        Assert.Equal("dus", product.Unit);
        Assert.Equal(3_000, product.CostPrice);
        Assert.Equal(4_000, product.SellPrice);
        Assert.Equal(20, product.Stock);
        Assert.Equal(5, product.MinStock);
        Assert.True(product.TrackExpiry);
        Assert.Equal("", product.ScalePlu);
        Assert.Contains(result.Notes, n => n.Contains("kedaluwarsa"));
    }

    [Theory]
    [InlineData("Ya", true)]
    [InlineData("y", true)]
    [InlineData("1", true)]
    [InlineData("TRUE", true)]
    [InlineData("Tidak", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public void Expiry_flag_accepts_common_yes_values(string text, bool expected)
    {
        var code = Code("e" + text);
        var path = Workbook(Standard, [code, "Produk", null, null, null, 1_000, null, null, text, null]);
        Assert.Equal(1, _excel.Import(path).Added);
        Assert.Equal(expected, _products.GetByBarcode(code)!.TrackExpiry);
    }

    [Fact]
    public void Rupiah_formatted_text_is_accepted_and_decimals_are_rejected()
    {
        var path = Workbook(Standard,
            [Code("r1"), "Format Rp", null, null, "Rp 1.500", "Rp 2.500", null, null, null, null],
            [Code("r2"), "Desimal", null, null, null, 1500.5, null, null, null, null]);
        var result = _excel.Import(path);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(2_500, _products.GetByBarcode(Code("r1"))!.SellPrice);
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 3:") && e.Contains("harga jual"));
    }

    [Fact]
    public void Invalid_rows_are_skipped_with_row_numbers_while_valid_rows_are_saved()
    {
        var path = Workbook(Standard,
            [Code("ok"), "Baik", null, null, 100, 200, 3, 1, null, null],                 // row 2
            [null, "Tanpa barcode", null, null, null, 500, null, null, null, null],        // row 3
            [Code("noname"), null, null, null, null, 500, null, null, null, null],        // row 4
            [Code("zero"), "Harga nol", null, null, null, 0, null, null, null, null],     // row 5
            [Code("text"), "Harga teks", null, null, null, "mahal", null, null, null, null], // row 6
            [Code("ok"), "Barcode ganda", null, null, null, 300, null, null, null, null], // row 7
            [Code("cost"), "Beli salah", null, null, "abc", 300, null, null, null, null], // row 8
            [Code("stock"), "Stok salah", null, null, null, 300, "1,5", null, null, null], // row 9
            [Code("# komentar"), "# catatan", null, null, null, null, null, null, null, null], // row 10 (ignored)
            [null, null, null, null, null, null, null, null, null, null]);                // row 11 (blank)
        var result = _excel.Import(path);

        Assert.Equal(1, result.Added);
        Assert.Equal(0, result.Updated);
        Assert.Equal(7, result.Skipped);
        Assert.Equal(7, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 3:") && e.Contains("barcode kosong"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 4:") && e.Contains("nama"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 5:") && e.Contains("harga jual"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 6:") && e.Contains("harga jual"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 7:") && e.Contains("ganda"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 8:") && e.Contains("harga beli"));
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 9:") && e.Contains("stok"));
        Assert.NotNull(_products.GetByBarcode(Code("ok")));
        Assert.Equal("Baik", _products.GetByBarcode(Code("ok"))!.Name); // the duplicate did not overwrite it
        Assert.Null(_products.GetByBarcode(Code("zero"), includeInactive: true));
    }

    [Fact]
    public void Existing_products_are_updated_without_changing_stock_and_keep_cost_when_blank()
    {
        var code = Code("up");
        _products.Save(new Product
        {
            Barcode = code, Name = "Lama", Category = "Lama", Unit = "pcs",
            CostPrice = 700, SellPrice = 900, Stock = 10, MinStock = 2
        });

        var path = Workbook(Standard,
            [code, "Baru", "Kategori Baru", "box", null, 1_200, 999, 4, "Ya", null]);
        var result = _excel.Import(path);
        Assert.Equal(1, result.Updated);
        Assert.Equal(0, result.Added);
        Assert.Contains(result.Notes, n => n.Contains("stok tidak diubah"));

        var product = _products.GetByBarcode(code)!;
        Assert.Equal("Baru", product.Name);
        Assert.Equal("Kategori Baru", product.Category);
        Assert.Equal("pcs", product.Unit); // base unit of an existing product is never changed by import
        Assert.Contains(result.Notes, n => n.StartsWith("Baris 2:") && n.Contains("satuan dasar"));
        Assert.Equal(1_200, product.SellPrice);
        Assert.Equal(700, product.CostPrice); // blank cost keeps the existing value
        Assert.Equal(10, product.Stock);      // stock column ignored for existing products
        Assert.Equal(4, product.MinStock);
        Assert.True(product.TrackExpiry);
    }

    [Fact]
    public void Existing_products_keep_min_stock_and_expiry_when_columns_are_missing_or_blank()
    {
        var code = Code("keepmin");
        _products.Save(new Product
        {
            Barcode = code, Name = "Lama", Category = "Kategori Lama", Unit = "pcs",
            CostPrice = 700, SellPrice = 900, Stock = 10, MinStock = 7, TrackExpiry = true
        });

        var missing = Workbook(["Barcode", "Nama", "HargaJual"], [code, "Baru", 1_000]);
        Assert.Equal(1, _excel.Import(missing).Updated);
        var product = _products.GetByBarcode(code)!;
        Assert.Equal(7, product.MinStock);
        Assert.True(product.TrackExpiry);
        Assert.Equal("Kategori Lama", product.Category);
        Assert.Equal(700, product.CostPrice);

        var blank = Workbook(Standard, [code, "Baru Lagi", null, null, null, 1_100, null, null, null, null]);
        Assert.Equal(1, _excel.Import(blank).Updated);
        product = _products.GetByBarcode(code)!;
        Assert.Equal(7, product.MinStock);
        Assert.True(product.TrackExpiry);
    }

    [Fact]
    public void Plu_column_validates_digits_and_length_and_can_clear_an_existing_plu()
    {
        var code = Code("plu");
        var plu = "9" + DateTime.UtcNow.Ticks; // unique per run, 19 digits
        var path = Workbook(Standard,
            [Code("p1"), "PLU huruf", null, null, null, 100, null, null, null, "12AB"],
            [Code("p2"), "PLU panjang", null, null, null, 100, null, null, null, new string('1', 21)],
            [code, "PLU baik", null, null, null, 100, null, null, null, plu]);
        var result = _excel.Import(path);
        Assert.Equal(1, result.Added);
        Assert.Equal(2, result.Skipped);
        Assert.All(result.Errors, e => Assert.Contains("PLU", e));
        Assert.Equal(plu, _products.GetByBarcode(code)!.ScalePlu);

        var withoutColumn = Workbook(["Barcode", "Nama", "HargaJual"], [code, "Tanpa kolom PLU", 100]);
        _excel.Import(withoutColumn);
        Assert.Equal(plu, _products.GetByBarcode(code)!.ScalePlu); // no PLU column: value untouched

        var clear = Workbook(Standard, [code, "PLU baik", null, null, null, 100, null, null, null, null]);
        Assert.Equal(1, _excel.Import(clear).Updated);
        Assert.Equal("", _products.GetByBarcode(code)!.ScalePlu);
    }

    [Fact]
    public void Plu_already_used_by_another_product_skips_only_that_row()
    {
        var plu = "8" + DateTime.UtcNow.Ticks;
        _products.Save(new Product { Barcode = Code("owner"), Name = "Pemilik PLU", ScalePlu = plu, SellPrice = 100, Unit = "gram" });

        var path = Workbook(Standard,
            [Code("clash"), "Bentrok", null, null, null, 100, null, null, null, plu],
            [Code("fine"), "Aman", null, null, null, 100, null, null, null, null],
            [Code("owner"), "Pemilik tetap", null, null, null, 150, null, null, null, plu]);
        var result = _excel.Import(path);

        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Updated);
        Assert.Equal(1, result.Skipped);
        Assert.Contains(result.Errors, e => e.StartsWith("Baris 2:") && e.Contains("sudah dipakai produk lain"));
        Assert.Null(_products.GetByBarcode(Code("clash"), includeInactive: true));
        Assert.NotNull(_products.GetByBarcode(Code("fine")));
        Assert.Equal(150, _products.GetByBarcode(Code("owner"))!.SellPrice);
    }

    [Fact]
    public void Cancellation_before_import_stops_without_saving()
    {
        var path = Workbook(Standard, [Code("c"), "Batal", null, null, null, 100, null, null, null, null]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => _excel.Import(path, cts.Token));
        Assert.Null(_products.GetByBarcode(Code("c"), includeInactive: true));
    }

    [Fact]
    public void Progress_is_reported_and_finishes_at_one_hundred_percent()
    {
        var path = Workbook(Standard, [Code("pr"), "Progres", null, null, null, 100, null, null, null, null]);
        var reports = new List<OperationProgress>();
        _excel.Import(path, progress: new Immediate(reports));
        Assert.NotEmpty(reports);
        Assert.Contains(reports, r => r.Message.Contains("Impor selesai"));
    }

    private sealed class Immediate(List<OperationProgress> sink) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => sink.Add(value);
    }
}
