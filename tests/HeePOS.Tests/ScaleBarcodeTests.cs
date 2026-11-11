using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ScaleBarcodeTests
{
    [Fact]
    public void Parses_price_and_weight_barcodes()
    {
        var settings = new SettingsRepository();
        var barcode = Ean13("2" + "000123" + "01250");
        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price")]);
            Assert.True(ScaleBarcode.TryParse(barcode, settings, out var price));
            Assert.Equal("000123", price.Plu);
            Assert.Equal(1_250, price.Value);
            Assert.False(price.IsWeight);

            settings.Set("scale.mode", "weight");
            Assert.True(ScaleBarcode.TryParse(barcode, settings, out var weight));
            Assert.True(weight.IsWeight);
            Assert.Equal(1_250, weight.Value);
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price")]);
        }
    }

    [Fact]
    public void Rejects_invalid_scale_barcodes()
    {
        var settings = new SettingsRepository();
        var valid = Ean13("2" + "000123" + "01250");
        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price")]);
            Assert.False(ScaleBarcode.TryParse("123", settings, out _));
            var wrongCheck = (char)(((valid[^1] - '0' + 1) % 10) + '0');
            Assert.False(ScaleBarcode.TryParse(valid[..12] + wrongCheck, settings, out _));
            Assert.False(ScaleBarcode.TryParse(Ean13("3" + "000123" + "01250"), settings, out _));
            settings.Set("scale.enabled", false);
            Assert.False(ScaleBarcode.TryParse(valid, settings, out _));
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price")]);
        }
    }

    [Fact]
    public void Cashier_adds_weighted_scale_item()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "SCALE-TEST-" + Guid.NewGuid().ToString("N"),
            ScalePlu = "000123",
            Name = "Daging timbang",
            Unit = "gram",
            Stock = 5_000,
            CostPrice = 10,
            SellPrice = 15
        };
        products.Save(product);

        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "weight")]);
            var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
            var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository());
            cashier.ScanText = Ean13("2" + "000123" + "01250");
            cashier.SubmitScan();

            var item = Assert.Single(cashier.Items);
            Assert.Equal(1_250, item.Qty);
            Assert.Equal(15, item.UnitPrice);
            Assert.Equal(18_750, item.LineTotal);
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price")]);
        }
    }

    private static string Ean13(string first12)
    {
        var sum = 0;
        for (var index = 0; index < first12.Length; index++)
        {
            var digit = first12[index] - '0';
            sum += index % 2 == 0 ? digit : digit * 3;
        }
        return first12 + ((10 - sum % 10) % 10);
    }
}
