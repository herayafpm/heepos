using System.IO;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SpreadsheetSecurityTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+628123456", "'+628123456")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("\tcmd", "'\tcmd")]
    [InlineData("-5000", "-5000")]
    [InlineData("1000", "1000")]
    [InlineData("Biasa", "Biasa")]
    [InlineData("", "")]
    public void Spreadsheet_text_neutralizes_formula_prefixes_and_keeps_numbers(string input, string expected)
        => Assert.Equal(expected, SpreadsheetText.Safe(input));

    [Fact]
    public void Report_excel_exporter_neutralizes_store_product_and_payment_formulas()
    {
        var dir = Directory.CreateTempSubdirectory("heepos-report-formula-").FullName;
        try
        {
            var path = Path.Combine(dir, "laporan.xlsx");
            ReportExcelExporter.Export(path, "=cmd|' /C calc'!A0", DateTime.Today, DateTime.Today,
                new ReportSummary { Transactions = 1, NetSales = 1000, Profit = 500 },
                [new DailyPoint { Date = DateTime.Today, Transactions = 1, Total = 1000, Profit = 500 }],
                [new TopProduct { Name = "=HYPERLINK(\"http://x\")", Qty = 1, Revenue = 1000 }],
                [new PaymentBreakdown { Method = "+cmd", Transactions = 1, Total = 1000 }]);
            using var wb = new XLWorkbook(path);
            var storeCell = wb.Worksheet("Ringkasan").Cell(2, 1);
            var productCell = wb.Worksheet("Produk Terlaris").Cell(2, 2);
            var paymentCell = wb.Worksheet("Pembayaran").Cell(2, 1);
            Assert.False(storeCell.HasFormula);
            Assert.False(productCell.HasFormula);
            Assert.False(paymentCell.HasFormula);
            Assert.Equal("=cmd|' /C calc'!A0", storeCell.GetString());
            Assert.Equal("=HYPERLINK(\"http://x\")", productCell.GetString());
            Assert.Equal("+cmd", paymentCell.GetString());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Sales_history_xlsx_and_accounting_csv_neutralize_formulas_from_transactions()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var product = new Product
        {
            Barcode = "FRM-" + suffix, Name = "=1+1", Stock = 5, CostPrice = 1000, SellPrice = 2000
        };
        new ProductRepository().Save(product);
        var sale = new Sale
        {
            Subtotal = 2000, Total = 2000, PaidAmount = 2000, PaymentMethod = "QRIS",
            Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = "=1+1", Qty = 1,
                UnitPrice = 2000, UnitCost = 1000, LineTotal = 2000 }],
            Payments = [new SalePayment { Method = "QRIS", Amount = 2000, Detail = "uji" }]
        };
        new SaleRepository().CreateSale(sale);
        // Simulasikan data berbahaya yang masuk lewat sinkronisasi/impor.
        using (var conn = Db.Open())
        {
            using var saleCmd = conn.CreateCommand();
            saleCmd.CommandText = "UPDATE sales SET payment_method='=cmd|'' /C calc''!A0' WHERE id=$id";
            saleCmd.AddParam("$id", sale.Id);
            saleCmd.ExecuteNonQuery();
            using var payCmd = conn.CreateCommand();
            payCmd.CommandText = "UPDATE sale_payments SET method='=cmd|'' /C calc''!A0', detail='@SUM(A1)' WHERE sale_id=$id";
            payCmd.AddParam("$id", sale.Id);
            payCmd.ExecuteNonQuery();
        }
        var dir = Directory.CreateTempSubdirectory("heepos-export-formula-").FullName;
        try
        {
            var history = Path.Combine(dir, "riwayat.xlsx");
            var service = new LocalDataExchangeService();
            service.ExportSalesHistory(history, DateTime.Today, DateTime.Today);
            using (var wb = new XLWorkbook(history))
            {
                var sales = wb.Worksheet("Penjualan");
                var saleRow = sales.RowsUsed().First(r => r.Cell(1).GetString() == sale.Number);
                Assert.False(saleRow.Cell(4).HasFormula);
                Assert.StartsWith("=cmd", saleRow.Cell(4).GetString());
                var itemRow = wb.Worksheet("Item").RowsUsed().First(r => r.Cell(1).GetString() == sale.Number);
                Assert.False(itemRow.Cell(3).HasFormula);
                Assert.Equal("=1+1", itemRow.Cell(3).GetString());
                var payRow = wb.Worksheet("Pembayaran").RowsUsed().First(r => r.Cell(1).GetString() == sale.Number);
                Assert.False(payRow.Cell(3).HasFormula);
                Assert.False(payRow.Cell(5).HasFormula);
                Assert.StartsWith("=cmd", payRow.Cell(3).GetString());
                Assert.Equal("@SUM(A1)", payRow.Cell(5).GetString());
            }

            var csvFolder = Path.Combine(dir, "csv");
            var files = service.ExportAccountingCsv(csvFolder, DateTime.Today, DateTime.Today);
            var salesCsv = File.ReadAllLines(files.Single(f => Path.GetFileName(f) == "penjualan.csv"));
            var row = salesCsv.First(line => line.Contains(sale.Number, StringComparison.Ordinal));
            Assert.Contains("'=cmd|' /C calc'!A0", row);
        }
        finally { Directory.Delete(dir, true); }
    }
}
