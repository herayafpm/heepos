using System;
using System.Linq;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class ReturnSettlementTests
{
    private static Sale TwoLineSale(long total)
        => new()
        {
            Total = total,
            Items =
            [
                new SaleItem { Id = 1, Qty = 3, LineTotal = 100 },
                new SaleItem { Id = 2, Qty = 1, LineTotal = 200 }
            ]
        };

    [Fact]
    public void Allocation_without_discount_equals_line_totals()
    {
        var sale = TwoLineSale(300);
        Assert.Equal(100, ReturnSettlement.LineAllocation(sale, sale.Items[0]));
        Assert.Equal(200, ReturnSettlement.LineAllocation(sale, sale.Items[1]));
    }

    [Fact]
    public void Allocation_preserves_every_rupiah_when_total_is_discounted()
    {
        var sale = TwoLineSale(299);
        var shares = sale.Items.Select(i => ReturnSettlement.LineAllocation(sale, i)).ToArray();
        Assert.Equal([99L, 200L], shares);
        Assert.Equal(299, shares.Sum());
    }

    [Fact]
    public void Partial_refunds_add_up_to_the_exact_line_allocation()
    {
        var sale = TwoLineSale(300);
        var item = sale.Items[0]; // allocation 100 over 3 units
        long refunded = 0;
        foreach (var qty in new long[] { 1, 1, 1 })
        {
            var refund = ReturnSettlement.ItemRefund(sale, item, qty);
            refunded += refund;
            item.ReturnedQty += qty;
            item.RefundedAmount += refund;
        }
        Assert.Equal(100, refunded);
        Assert.Equal(0, item.ReturnableQty);
    }

    [Fact]
    public void Refund_of_zero_quantity_is_zero_and_invalid_quantities_are_rejected()
    {
        var sale = TwoLineSale(300);
        var item = sale.Items[0];
        Assert.Equal(0, ReturnSettlement.ItemRefund(sale, item, 0));
        Assert.Throws<InvalidOperationException>(() => ReturnSettlement.ItemRefund(sale, item, 4));
        Assert.Throws<InvalidOperationException>(() => ReturnSettlement.ItemRefund(sale, item, -1));
    }

    [Fact]
    public void Unknown_item_or_empty_sale_is_rejected()
    {
        var sale = TwoLineSale(300);
        Assert.Throws<InvalidOperationException>(() =>
            ReturnSettlement.LineAllocation(sale, new SaleItem { Id = 99, Qty = 1, LineTotal = 10 }));
        var empty = new Sale { Total = 0, Items = [new SaleItem { Id = 1, Qty = 1, LineTotal = 0 }] };
        Assert.Throws<InvalidOperationException>(() => ReturnSettlement.LineAllocation(empty, empty.Items[0]));
    }
}
