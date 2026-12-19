using System;
using System.Collections.Generic;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class MarginReportTests
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public void Report_shows_net_profit_after_returns_and_skips_voided_sales()
    {
        var products = new ProductRepository(); var sales = new SaleRepository();
        var p = new Product { Barcode = $"MG-{_tag}", Name = $"Margin {_tag}", Unit = "pcs", CostPrice = 2_000, SellPrice = 3_000, Stock = 50 };
        var voided = new Product { Barcode = $"MV-{_tag}", Name = $"Batal {_tag}", Unit = "pcs", CostPrice = 2_000, SellPrice = 3_000, Stock = 50 };
        products.Save(p); products.Save(voided);
        Sale Make(Product x, int qty) => new()
        {
            Subtotal = 3_000L * qty, Total = 3_000L * qty, PaidAmount = 3_000L * qty, PaymentMethod = "QRIS",
            Items = [new SaleItem { ProductId = x.Id, Barcode = x.Barcode, Name = x.Name, Qty = qty, UnitPrice = 3_000, UnitCost = 2_000, LineTotal = 3_000L * qty }]
        };
        var sale = sales.CreateSale(Make(p, 4));
        sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "retur");
        sales.VoidSale(sales.CreateSale(Make(voided, 2)).Id, "batal");

        var report = new OperationalReportRepository().Load(OperationalReportKind.Margin, DateTime.Today, DateTime.Today);

        Assert.Equal("LAPORAN LABA PER PRODUK", report.Title);
        Assert.Contains(p.Name, report.Body);
        // 3 terjual: pendapatan 9.000, modal 6.000, laba 3.000
        Assert.Contains("Terjual 3", report.Body);
        Assert.DoesNotContain(voided.Name, report.Body);
    }
}
