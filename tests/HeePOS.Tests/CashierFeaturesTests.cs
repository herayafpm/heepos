using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CashierFeaturesTests : IDisposable
{
    private readonly ProductRepository _products = new();
    private readonly SaleRepository _sales = new();

    private readonly CashDrawerRepository _drawer = new();

    // Penjualan tunai butuh shift terbuka; database dipakai bersama sehingga laci ditutup lagi.
    public CashierFeaturesTests()
    {
        CloseOpenShift();
        _drawer.Open(100_000, "Kasir", "uji fitur kasir");
    }

    public void Dispose() => CloseOpenShift();

    private void CloseOpenShift()
    {
        var open = _drawer.GetOpenShift();
        if (open is not null) _drawer.Close(open.Id, _drawer.GetExpectedCash(open.Id), "uji");
    }

    private Product NewProduct(bool stockless, long price = 1_234, long stock = 10, bool favorite = false)
    {
        var product = new Product
        {
            Barcode = "FITUR-" + Guid.NewGuid().ToString("N"),
            Name = "Fitur " + Guid.NewGuid().ToString("N"),
            Stock = stock,
            SellPrice = price,
            CostPrice = 500,
            IsStockless = stockless,
            IsFavorite = favorite
        };
        _products.Save(product);
        return _products.GetById(product.Id)!;
    }

    private static Sale SaleFor(Product product, long rounding, string method)
    {
        var total = product.SellPrice - rounding;
        return new Sale
        {
            Subtotal = product.SellPrice,
            Total = total,
            Rounding = rounding,
            PaidAmount = total,
            PaymentMethod = method,
            Items =
            [
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 1,
                    UnitPrice = product.SellPrice,
                    UnitCost = 500,
                    LineTotal = product.SellPrice
                }
            ]
        };
    }

    [Theory]
    [InlineData(1_234, 100, 34)]
    [InlineData(1_234, 500, 234)]
    [InlineData(1_500, 500, 0)]
    [InlineData(400, 500, 0)]
    [InlineData(1_234, 0, 0)]
    public void Cash_rounding_always_rounds_down(long total, long step, long expected)
        => Assert.Equal(expected, CashRounding.Amount(total, step));

    [Fact]
    public void Cash_sale_keeps_its_rounding()
    {
        var product = NewProduct(stockless: false);
        var id = _sales.CreateSale(SaleFor(product, 34, "Tunai")).Id;

        var saved = _sales.GetSale(id)!;
        Assert.Equal(1_200, saved.Total);
        Assert.Equal(34, saved.Rounding);
    }

    [Fact]
    public void Rounding_is_rejected_for_non_cash_payment()
    {
        var product = NewProduct(stockless: false);

        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(SaleFor(product, 34, "QRIS")));
        Assert.Equal(10, _products.GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Stockless_product_sells_and_voids_without_touching_stock()
    {
        var product = NewProduct(stockless: true);
        Assert.Equal(0, product.Stock);

        var id = _sales.CreateSale(SaleFor(product, 0, "Tunai")).Id;
        Assert.Equal(0, _products.GetById(product.Id)!.Stock);
        Assert.True(_sales.GetSale(id)!.Items.Single().IsStockless);

        _sales.VoidSale(id, "uji");
        Assert.Equal(0, _products.GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Stockless_product_returns_without_restocking()
    {
        var product = NewProduct(stockless: true);
        var id = _sales.CreateSale(SaleFor(product, 0, "Tunai")).Id;
        var item = _sales.GetSale(id)!.Items.Single();

        var result = _sales.CreateReturn(id, new() { [item.Id] = 1 }, restock: true, note: "uji");

        Assert.Equal(1_234, result.RefundAmount);
        Assert.Equal(0, _products.GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Product_with_stock_cannot_become_stockless()
    {
        var product = NewProduct(stockless: false);
        product.IsStockless = true;

        Assert.Throws<InvalidOperationException>(() => _products.Save(product));
    }

    [Fact]
    public void Stockless_product_rejects_stock_in()
    {
        var product = NewProduct(stockless: true);

        Assert.Throws<InvalidOperationException>(() => _products.StockIn(product.Id, 5, 500, "Pemasok", null, "uji"));
    }

    [Fact]
    public void Favorite_flag_is_listed_for_cashier()
    {
        var product = NewProduct(stockless: true, favorite: true);

        Assert.Contains(_products.GetFavorites(1_000), p => p.Id == product.Id);
    }
}
