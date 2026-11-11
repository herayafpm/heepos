using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class PaymentSettlementTests
{
    [Fact]
    public void Change_comes_from_cash_tender()
    {
        var change = PaymentSettlement.CalculateChange(100_000,
            [new SalePayment { Method = "Tunai", Amount = 150_000 }]);
        Assert.Equal(50_000, change);
    }

    [Fact]
    public void Split_payment_change_uses_cash_portion()
    {
        var change = PaymentSettlement.CalculateChange(100_000,
        [
            new SalePayment { Method = "Tunai", Amount = 70_000 },
            new SalePayment { Method = "QRIS", Amount = 50_000 }
        ]);
        Assert.Equal(20_000, change);
    }

    [Fact]
    public void Rejects_underpayment()
    {
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(100_000,
            [new SalePayment { Method = "Tunai", Amount = 99_999 }]));
    }

    [Fact]
    public void Rejects_change_from_non_cash_payment()
    {
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(100_000,
            [new SalePayment { Method = "QRIS", Amount = 110_000 }]));
    }

    [Fact]
    public void Rejects_unknown_payment_method()
    {
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(100_000,
            [new SalePayment { Method = "Kartu", Amount = 100_000 }]));
    }
}
