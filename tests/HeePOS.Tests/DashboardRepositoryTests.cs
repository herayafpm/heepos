using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class DashboardRepositoryTests
{
    private readonly DashboardRepository _dashboard = new();
    private readonly ProductRepository _products = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private Product NewProduct(long stock, long min)
    {
        var p = new Product { Barcode = $"DB-{_tag}-{Guid.NewGuid().ToString("N")[..6]}", Name = "Dash " + _tag, Unit = "pcs", CostPrice = 1_000, SellPrice = 1_500, Stock = stock, MinStock = min };
        _products.Save(p);
        return p;
    }

    [Fact]
    public void Low_stock_and_out_of_stock_counts_increase_with_matching_products()
    {
        var before = _dashboard.GetSnapshot();
        NewProduct(stock: 2, min: 5);   // low
        NewProduct(stock: 0, min: 5);   // low and empty
        NewProduct(stock: 50, min: 5);  // fine
        var after = _dashboard.GetSnapshot();

        Assert.Equal(before.LowStockCount + 2, after.LowStockCount);
        Assert.Equal(before.OutOfStockCount + 1, after.OutOfStockCount);
        Assert.True(after.Alerts.Count <= 10);
    }

    [Fact]
    public void Expiry_counts_split_expired_from_expiring_soon_and_ignore_far_dates()
    {
        var before = _dashboard.GetSnapshot();
        var p = NewProduct(stock: 0, min: 0);
        _products.StockIn(p.Id, 3, 1_000, "Uji", DateTime.Today.AddDays(-2), "kedaluwarsa");
        _products.StockIn(p.Id, 3, 1_000, "Uji", DateTime.Today.AddDays(10), "segera");
        _products.StockIn(p.Id, 3, 1_000, "Uji", DateTime.Today.AddDays(DashboardRepository.ExpiryWarningDays + 30), "jauh");
        _products.StockIn(p.Id, 3, 1_000, "Uji", null, "tanpa tanggal");
        var after = _dashboard.GetSnapshot();

        Assert.Equal(before.ExpiredCount + 1, after.ExpiredCount);
        Assert.Equal(before.ExpiringSoonCount + 1, after.ExpiringSoonCount);
    }

    [Fact]
    public void Supplier_debt_counts_open_invoices_and_flags_overdue_ones()
    {
        var before = _dashboard.GetSnapshot();
        var supplier = new Supplier { Name = "Dash pemasok " + _tag };
        new SupplierRepository().Save(supplier);
        var finance = new SupplierFinanceRepository();
        finance.AddOpeningInvoice(supplier.Id, "A-" + _tag, DateTime.Today.AddDays(-20), DateTime.Today.AddDays(-5), 100_000, "lewat");
        finance.AddOpeningInvoice(supplier.Id, "B-" + _tag, DateTime.Today, DateTime.Today.AddDays(10), 50_000, "belum");
        var after = _dashboard.GetSnapshot();

        Assert.Equal(before.SupplierDebt + 150_000, after.SupplierDebt);
        Assert.True(after.CustomerCredit >= 0);
        Assert.Equal(before.SupplierOverdue + 100_000, after.SupplierOverdue);
        Assert.Equal(before.OverdueInvoiceCount + 1, after.OverdueInvoiceCount);
    }

    [Fact]
    public void Open_shift_cash_and_seven_day_series_are_reported()
    {
        var drawer = new CashDrawerRepository();
        if (drawer.GetOpenShift() == null) drawer.Open(250_000, "Uji", "dashboard");
        var shift = drawer.GetOpenShift()!;
        var snapshot = _dashboard.GetSnapshot();

        Assert.Equal(drawer.GetExpectedCash(shift.Id), snapshot.OpenShiftExpectedCash);
        Assert.True(snapshot.Last7Days.Count <= 7);
        Assert.All(snapshot.Last7Days, d => Assert.InRange(d.Date, DateTime.Today.AddDays(-6), DateTime.Today));
    }

    [Fact]
    public void Sales_change_percent_compares_with_yesterday_and_is_null_without_baseline()
    {
        Assert.Null(new DashboardSnapshot().SalesChangePercent);
        var snapshot = new DashboardSnapshot
        {
            Today = new ReportSummary { NetSales = 150_000 }, Yesterday = new ReportSummary { NetSales = 100_000 }
        };
        Assert.Equal(50m, snapshot.SalesChangePercent);
        Assert.Equal(-25m, new DashboardSnapshot
        {
            Today = new ReportSummary { NetSales = 75_000 }, Yesterday = new ReportSummary { NetSales = 100_000 }
        }.SalesChangePercent);
    }
}
