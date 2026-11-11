using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class SaleTotalsTests
{
    [Fact]
    public void Accepts_consistent_exclusive_tax_sale()
    {
        var sale = BuildSale(total: 19_250, taxAmount: 1_750);
        SaleTotals.Verify(sale);
    }

    [Fact]
    public void Accepts_included_tax_sale()
    {
        var sale = new Sale
        {
            Subtotal = 11_100,
            ItemDiscountTotal = 0,
            TaxRate = 11,
            TaxIncluded = true,
            TaxAmount = 1_100,
            Total = 11_100,
            Items = [new SaleItem { Qty = 1, UnitPrice = 11_100, LineTotal = 11_100 }]
        };

        SaleTotals.Verify(sale);
    }

    [Fact]
    public void Rejects_total_that_does_not_match_lines()
    {
        var sale = BuildSale(total: 19_000, taxAmount: 1_750);
        var error = Assert.Throws<InvalidOperationException>(() => SaleTotals.Verify(sale));
        Assert.Contains("Total transaksi", error.Message);
    }

    [Fact]
    public void Rejects_tax_that_does_not_match_rate()
    {
        var sale = BuildSale(total: 19_250, taxAmount: 1_000);
        var error = Assert.Throws<InvalidOperationException>(() => SaleTotals.Verify(sale));
        Assert.Contains("pajak", error.Message);
    }

    [Fact]
    public void Rejects_subtotal_that_does_not_match_items()
    {
        var sale = BuildSale(total: 19_250, taxAmount: 1_750);
        sale.Subtotal = 20_000;
        var error = Assert.Throws<InvalidOperationException>(() => SaleTotals.Verify(sale));
        Assert.Contains("Subtotal", error.Message);
    }

    [Fact]
    public void Rejects_transaction_discount_above_subtotal()
    {
        var sale = BuildSale(total: 19_250, taxAmount: 1_750);
        sale.TransactionDiscount = sale.Subtotal + 1;
        Assert.Throws<InvalidOperationException>(() => SaleTotals.Verify(sale));
    }

    private static Sale BuildSale(long total, long taxAmount) => new()
    {
        Subtotal = 19_000,
        ItemDiscountTotal = 1_000,
        TransactionDiscount = 1_000,
        MemberDiscount = 500,
        TaxRate = 10,
        TaxIncluded = false,
        TaxAmount = taxAmount,
        Total = total,
        Items =
        [
            new SaleItem { Qty = 1, UnitPrice = 10_000, DiscountAmount = 1_000, LineTotal = 9_000 },
            new SaleItem { Qty = 2, UnitPrice = 5_000, DiscountAmount = 0, LineTotal = 10_000 }
        ]
    };
}
