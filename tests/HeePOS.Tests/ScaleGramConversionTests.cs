using System;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ScaleGramConversionTests
{
    [Theory]
    [InlineData(5_000, 50, false, 100)]     // Rp50/gram → Rp5.000 buys 100 g
    [InlineData(5_000, 92_500, true, 54)]   // Rp92.500/kg → 54,05 g
    [InlineData(92_500, 92_500, true, 1_000)]
    [InlineData(1, 92_500, true, 0)]        // too small to weigh: rounds to 0 g
    [InlineData(0, 50, false, 0)]
    [InlineData(5_000, 0, false, 0)]
    public void Grams_for_price_converts_with_gram_or_kg_pricing(long price, long sell, bool kg, long expected)
        => Assert.Equal(expected, ScaleBarcode.GramsForPrice(price, sell, kg));

    [Theory]
    [InlineData("gram", true)]
    [InlineData(" Gram ", true)]
    [InlineData("g", true)]
    [InlineData("pcs", false)]
    [InlineData("kg", false)]
    [InlineData(null, false)]
    public void Gram_unit_detection(string? unit, bool expected)
        => Assert.Equal(expected, ScaleBarcode.IsGramUnit(unit));

    [Fact]
    public void Price_label_on_a_gram_product_deducts_the_grams_it_buys_and_rejects_tampered_weight()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var plu = Random.Shared.Next(100_000, 999_999).ToString();
        var product = new Product
        {
            Barcode = "SCALE-PRICE-" + Guid.NewGuid().ToString("N"), ScalePlu = plu, Name = "Beras curah",
            Unit = "gram", Stock = 10_000, CostPrice = 10, SellPrice = 50
        };
        products.Save(product);

        Sale Build(long grams, long price) => new()
        {
            Subtotal = price, Total = price, PaidAmount = price, PaymentMethod = "QRIS",
            Items = [new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitFactor = grams, UnitName = $"{grams} g", UnitPrice = price, UnitCost = 10 * grams,
                LineTotal = price, IsScalePrice = true
            }]
        };

        var previous = settings.Get(ScaleBarcode.PricePerSetting, "gram");
        try
        {
            settings.Set(ScaleBarcode.PricePerSetting, "gram");
            // Rp5.000 at Rp50/gram = 100 g.
            new SaleRepository().CreateSale(Build(100, 5_000));
            Assert.Equal(9_900, products.GetById(product.Id)!.Stock);

            // Claiming 1 g (or 500 g) for the same price is rejected and stock is untouched.
            Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(Build(500, 5_000)));
            Assert.Equal(9_900, products.GetById(product.Id)!.Stock);

            // Under kg pricing the same product price means Rp50/kg: 5.000 buys 100.000 g, beyond stock.
            settings.Set(ScaleBarcode.PricePerSetting, "kg");
            Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(Build(100, 5_000)));
        }
        finally
        {
            settings.Set(ScaleBarcode.PricePerSetting, previous.Length == 0 ? "gram" : previous);
        }
    }
}
