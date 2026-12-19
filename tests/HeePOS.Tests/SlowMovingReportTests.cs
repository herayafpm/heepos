using System;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SlowMovingReportTests
{
    private readonly ProductRepository _products = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private Product NewProduct(string label, long stock)
    {
        var p = new Product { Barcode = $"SLOW-{_tag}-{label}", Name = $"Lambat {label} {_tag}", Unit = "pcs", CostPrice = 2_000, SellPrice = 3_000, Stock = stock };
        _products.Save(p);
        return p;
    }

    [Fact]
    public void Report_lists_stocked_products_without_sales_and_skips_sold_or_empty_ones()
    {
        var idle = NewProduct("idle", 5);
        var sold = NewProduct("sold", 5);
        var empty = NewProduct("empty", 0);
        new SaleRepository().CreateSale(new Sale
        {
            Subtotal = 3_000, Total = 3_000, PaidAmount = 3_000, PaymentMethod = "QRIS",
            Items = [new SaleItem { ProductId = sold.Id, Barcode = sold.Barcode, Name = sold.Name, Qty = 1, UnitPrice = 3_000, UnitCost = 2_000, LineTotal = 3_000 }]
        });

        var report = new OperationalReportRepository().Load(OperationalReportKind.SlowMoving, DateTime.Today, DateTime.Today);

        Assert.Equal("LAPORAN STOK LAMBAT / MATI", report.Title);
        Assert.Contains(idle.Name, report.Body);
        Assert.Contains("Modal tertahan Rp10.000", report.Body.Replace("Rp 10.000", "Rp10.000"));
        Assert.Contains("belum pernah terjual", report.Body);
        Assert.DoesNotContain(sold.Name, report.Body);
        Assert.DoesNotContain(empty.Name, report.Body);
        Assert.Contains("Total modal tertahan", report.Body);
    }

    [Fact]
    public void A_period_without_sales_of_a_product_lists_it_with_its_last_sale_date()
    {
        var product = NewProduct("past", 4);
        new SaleRepository().CreateSale(new Sale
        {
            Subtotal = 3_000, Total = 3_000, PaidAmount = 3_000, PaymentMethod = "QRIS",
            Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1, UnitPrice = 3_000, UnitCost = 2_000, LineTotal = 3_000 }]
        });

        // Looking at last month only: the sale made today is outside the period.
        var report = new OperationalReportRepository().Load(OperationalReportKind.SlowMoving, DateTime.Today.AddDays(-40), DateTime.Today.AddDays(-10));

        Assert.Contains(product.Name, report.Body);
        Assert.Contains($"terakhir terjual {DateTime.Today:dd/MM/yyyy}", report.Body);
    }
}
