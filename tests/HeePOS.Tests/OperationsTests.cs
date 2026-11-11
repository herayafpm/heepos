using System;
using System.Collections.Generic;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class OperationsTests
{
    [Fact]
    public void Cash_shift_tracks_movements_and_difference()
    {
        var cash = new CashDrawerRepository();
        var existing = cash.GetOpenShift();
        if (existing is not null)
            cash.Close(existing.Id, cash.GetExpectedCash(existing.Id), "test cleanup");

        var shift = cash.Open(1_000, "Uji", "test");
        CashShift? closed = null;
        try
        {
            cash.AddMovement(shift.Id, "in", 500, "modal");
            Assert.Equal(1_500, cash.GetExpectedCash(shift.Id));
        }
        finally
        {
            closed = cash.Close(shift.Id, 1_450, "test");
        }

        Assert.NotNull(closed);
        Assert.Equal(1_500, closed!.ExpectedCash ?? 0);
        Assert.Equal(-50, closed.Difference ?? 0);
    }

    [Fact]
    public void Sale_return_refunds_and_restocks()
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var product = new Product
        {
            Barcode = "RETURN-XUNIT-" + Guid.NewGuid().ToString("N"),
            Name = "Retur xUnit",
            Stock = 5,
            CostPrice = 500,
            SellPrice = 1_000
        };
        products.Save(product);

        var sale = new Sale
        {
            Subtotal = 2_000,
            Total = 2_000,
            PaidAmount = 2_000,
            PaymentMethod = "QRIS",
            Items =
            [
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 2,
                    UnitPrice = 1_000,
                    UnitCost = 500,
                    LineTotal = 2_000
                }
            ],
            Payments = [new SalePayment { Method = "QRIS", Amount = 2_000 }]
        };
        sales.CreateSale(sale);

        var result = sales.CreateReturn(sale.Id,
            new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "Uji retur");

        Assert.Equal(1_000, result.RefundAmount);
        Assert.True(result.Restocked);
        Assert.Equal(4, products.GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Stock_opname_commit_adjusts_stock()
    {
        var products = new ProductRepository();
        var opnames = new StockOpnameRepository();
        var product = new Product
        {
            Barcode = "OPNAME-XUNIT-" + Guid.NewGuid().ToString("N"),
            Name = "Opname xUnit",
            Stock = 10,
            CostPrice = 500,
            SellPrice = 1_000
        };
        products.Save(product);

        var id = opnames.Commit(new Dictionary<long, long> { [product.Id] = 7 }, "Uji opname");
        var opname = opnames.GetById(id)!;

        Assert.Equal(7, products.GetById(product.Id)!.Stock);
        var item = Assert.Single(opname.Items);
        Assert.Equal(-3, item.Difference);
    }

    [Fact]
    public void Pin_locks_after_five_failures()
    {
        var settings = new SettingsRepository();
        var auth = new AuthService(settings);
        try
        {
            auth.SetPin("1234");
            Assert.True(auth.VerifyPin("1234"));
            for (var attempt = 0; attempt < 5; attempt++)
                Assert.False(auth.VerifyPin("0000"));

            Assert.True(auth.PinLockRemainingSeconds() > 0);
            Assert.False(auth.VerifyPin("1234"));
        }
        finally
        {
            auth.DisablePin();
            auth.ResetPinFailures();
        }
    }
}
