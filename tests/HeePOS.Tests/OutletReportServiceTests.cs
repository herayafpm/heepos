using System.IO;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class OutletReportServiceTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static Product NewProduct(string name, long sell, long cost, long stock = 10)
    {
        var product = new Product { Barcode = Unique("B"), Name = name, SellPrice = sell, CostPrice = cost, Stock = stock };
        new ProductRepository().Save(product);
        return product;
    }

    private static Sale CreateSale(Product product, long price, long cost, string method)
    {
        var sale = new Sale
        {
            Subtotal = price, Total = price, PaidAmount = price, PaymentMethod = method,
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = price, UnitCost = cost, LineTotal = price, UnitName = product.Unit
            }]
        };
        new SaleRepository().CreateSale(sale);
        return sale;
    }

    [Fact]
    public void Consolidated_report_aggregates_main_and_separate_outlet_databases()
    {
        var outlets = new OutletRepository();
        var defaultOutlet = outlets.GetAll().Single(o => o.IsDefault);
        var mainBranch = outlets.Save(new Outlet { Code = Unique("MN"), Name = "Cabang Utama " + Unique("N") });
        var separateBranch = outlets.Save(new Outlet { Code = Unique("SP"), Name = "Cabang Terpisah " + Unique("N") });
        var separatePath = OutletDatabaseService.CreateOutletDatabase(separateBranch);
        try
        {
            outlets.SetCurrent(mainBranch.Id);
            var mainProduct = NewProduct("Produk Cabang Utama", 15_000, 6_000);
            CreateSale(mainProduct, 15_000, 6_000, "QRIS");
            new BusinessReportRepository().AddExpense("Operasional", 2_000, "Transfer", "REF-" + Unique("1"), "Biaya cabang utama");

            using (Db.UseOutletDatabase(separatePath))
            {
                new CashDrawerRepository().Open(100_000, "Kasir", "uji laporan konsolidasi");
                var productQris = NewProduct("Produk Cabang QRIS", 20_000, 8_000);
                CreateSale(productQris, 20_000, 8_000, "QRIS");
                var productCash = NewProduct("Produk Cabang Tunai", 10_000, 4_000);
                CreateSale(productCash, 10_000, 4_000, "Tunai");
                new BusinessReportRepository().AddExpense("Operasional", 5_000, "Transfer", "REF-" + Unique("1"), "Biaya cabang terpisah");
            }

            var report = new OutletReportService().GetReport(DateTime.Today, DateTime.Today);
            var mainRow = report.Rows.Single(r => r.OutletId == mainBranch.Id);
            Assert.False(mainRow.HasError, mainRow.Error);
            Assert.Equal(1, mainRow.Transactions);
            Assert.Equal(15_000, mainRow.NetSales);
            Assert.Equal(9_000, mainRow.Profit);
            Assert.Equal(0, mainRow.CashSales);
            Assert.Equal(2_000, mainRow.Expenses);

            var separateRow = report.Rows.Single(r => r.OutletId == separateBranch.Id);
            Assert.False(separateRow.HasError, separateRow.Error);
            Assert.Equal(2, separateRow.Transactions);
            Assert.Equal(30_000, separateRow.NetSales);
            Assert.Equal(18_000, separateRow.Profit);
            Assert.Equal(10_000, separateRow.CashSales);
            Assert.Equal(5_000, separateRow.Expenses);
            Assert.Equal(110_000, separateRow.OpenShiftCash);

            Assert.Equal(report.Rows.Sum(r => r.Transactions), report.Transactions);
            Assert.Equal(report.Rows.Sum(r => r.NetSales), report.NetSales);
            Assert.Equal(report.Rows.Sum(r => r.Profit), report.Profit);
            Assert.Equal(report.Rows.Sum(r => r.CashSales), report.CashSales);
            Assert.Equal(report.Rows.Sum(r => r.Expenses), report.Expenses);
            Assert.Equal(report.Rows.Sum(r => r.OpenShiftCash), report.OpenShiftCash);
        }
        finally
        {
            outlets.SetCurrent(defaultOutlet.Id);
            foreach (var outlet in new[] { mainBranch, separateBranch })
            {
                try
                {
                    outlets.Save(new Outlet { Id = outlet.Id, Code = outlet.Code, Name = outlet.Name, Active = false });
                }
                catch { }
            }
        }
    }

    [Fact]
    public void Consolidated_report_reports_missing_and_corrupt_outlet_database_without_aborting()
    {
        var outlets = new OutletRepository();
        var missing = outlets.Save(new Outlet { Code = Unique("MS"), Name = "Cabang Hilang " + Unique("N") });
        var corrupt = outlets.Save(new Outlet { Code = Unique("CR"), Name = "Cabang Rusak " + Unique("N") });
        var corruptRelative = Path.Combine("outlets", "RUSAK-" + Unique("R"), "pos.db").Replace('\\', '/');
        var corruptFull = OutletDatabaseService.ResolveFullPath(corruptRelative);
        try
        {
            outlets.UpdateDbPath(missing.Id, Path.Combine("outlets", "HILANG-" + Unique("H"), "pos.db").Replace('\\', '/'));
            Directory.CreateDirectory(Path.GetDirectoryName(corruptFull)!);
            File.WriteAllText(corruptFull, new string('x', 128));
            outlets.UpdateDbPath(corrupt.Id, corruptRelative);

            var report = new OutletReportService().GetReport(DateTime.Today, DateTime.Today);
            var missingRow = report.Rows.Single(r => r.OutletId == missing.Id);
            Assert.True(missingRow.HasError);
            Assert.Contains("tidak ditemukan", missingRow.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("GAGAL", missingRow.Label);

            var corruptRow = report.Rows.Single(r => r.OutletId == corrupt.Id);
            Assert.True(corruptRow.HasError);
            Assert.False(string.IsNullOrWhiteSpace(corruptRow.Error));
            Assert.True(report.HasErrors);
            Assert.True(report.ErrorCount >= 2);
            Assert.Equal(report.Rows.Count(r => r.HasError), report.ErrorCount);
            Assert.Equal(report.Rows.Sum(r => r.NetSales), report.NetSales);
        }
        finally
        {
            foreach (var outlet in new[] { missing, corrupt })
            {
                try
                {
                    outlets.Save(new Outlet { Id = outlet.Id, Code = outlet.Code, Name = outlet.Name, Active = false });
                }
                catch { }
            }
            try { if (Directory.Exists(Path.GetDirectoryName(corruptFull)!)) Directory.Delete(Path.GetDirectoryName(corruptFull)!, true); }
            catch (IOException) { }
        }
    }
}
