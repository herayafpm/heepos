using System;
using System.IO;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ExcelScalePluTests
{
    [Fact]
    public void Imports_scale_plu_and_skips_duplicate_plu_rows()
    {
        var path = Path.Combine(TestBootstrap.DataDirectory, "plu-" + Guid.NewGuid().ToString("N") + ".xlsx");
        var barcode1 = "PLU-" + Guid.NewGuid().ToString("N");
        var barcode2 = "PLU-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.Worksheets.Add("Produk");
                sheet.Cell(1, 1).Value = "Barcode";
                sheet.Cell(1, 2).Value = "Nama";
                sheet.Cell(1, 3).Value = "HargaJual";
                sheet.Cell(1, 4).Value = "PLU";
                sheet.Cell(2, 1).Value = barcode1;
                sheet.Cell(2, 2).Value = "Timbang A";
                sheet.Cell(2, 3).Value = 1000;
                sheet.Cell(2, 4).Value = "000123";
                sheet.Cell(3, 1).Value = barcode2;
                sheet.Cell(3, 2).Value = "Timbang B";
                sheet.Cell(3, 3).Value = 2000;
                sheet.Cell(3, 4).Value = "000123";
                workbook.SaveAs(path);
            }

            var result = new ExcelService(new ProductRepository()).Import(path);
            Assert.Equal(1, result.Added);
            Assert.Equal(1, result.Skipped);
            Assert.Contains(result.Errors, error => error.Contains("PLU"));

            var product = new ProductRepository().GetByBarcode(barcode1);
            Assert.NotNull(product);
            Assert.Equal("000123", product!.ScalePlu);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
