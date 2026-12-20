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
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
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
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
        }
    }

    [Theory]
    [InlineData(4, "2", "0001234", "1250", "0001234", 1_250)]
    [InlineData(6, "2", "00123", "012500", "00123", 12_500)]
    public void Supports_configurable_value_digits(int digits, string prefix, string plu,
        string value, string expectedPlu, long expectedValue)
    {
        var settings = new SettingsRepository();
        settings.SetMany([("scale.enabled", true), ("scale.prefix", prefix),
            ("scale.mode", "price"), ("scale.value_digits", digits)]);
        try
        {
            var barcode = Ean13(prefix + plu + value);
            Assert.True(ScaleBarcode.TryParse(barcode, settings, out var parsed));
            Assert.Equal(expectedPlu, parsed.Plu);
            Assert.Equal(expectedValue, parsed.Value);
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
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
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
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
            ScalePlu = "777777",
            Name = "Daging timbang",
            Unit = "gram",
            Stock = 5_000,
            CostPrice = 10,
            SellPrice = 15
        };
        products.Save(product);

        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "weight"), ("scale.value_digits", 5)]);
            var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
            new CartDraftRepository().Save(null);
            var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository());
            cashier.ScanText = Ean13("2" + "777777" + "01250");
            cashier.SubmitScan();

            var item = Assert.Single(cashier.Items);
            Assert.Equal(1_250, item.Qty);
            Assert.Equal(15, item.UnitPrice);
            Assert.Equal(18_750, item.LineTotal);

            // Sesudah aplikasi dibuka ulang, gram dan harga timbangan tetap sama.
            var resumed = Assert.Single(new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository()).Items);
            Assert.True(resumed.IsScalePrice);
            Assert.Equal((item.Qty, item.UnitPrice, item.UnitFactor, item.LineTotal),
                (resumed.Qty, resumed.UnitPrice, resumed.UnitFactor, resumed.LineTotal));
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
        }
    }

    [Fact]
    public void Price_mode_scale_item_can_be_paid_and_support_key_is_embedded()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "SCALE-PAY-" + Guid.NewGuid().ToString("N"),
            ScalePlu = "888888",
            Name = "Sayur timbang",
            Unit = "pcs",
            Stock = 100,
            CostPrice = 500,
            SellPrice = 2_000
        };
        products.Save(product);
        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
            var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
            new CartDraftRepository().Save(null);
            var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository());
            cashier.ScanText = Ean13("2" + "888888" + "01250");
            cashier.SubmitScan();
            var item = Assert.Single(cashier.Items);
            Assert.True(item.IsScalePrice);
            Assert.Equal(1_250, item.UnitPrice);

            var saleItem = new SaleItem
            {
                ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 1_250, UnitCost = 500, LineTotal = 1_250, IsScalePrice = true
            };
            var sale = new Sale
            {
                Subtotal = 1_250, Total = 1_250, PaidAmount = 1_250, PaymentMethod = "QRIS",
                Items = [saleItem]
            };
            new SaleRepository().CreateSale(sale);
            Assert.Equal(1_250, sale.Total);

            // Without the scale flag the same price must still be rejected.
            var tampered = new Sale
            {
                Subtotal = 1_250, Total = 1_250, PaidAmount = 1_250, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                    Qty = 1, UnitPrice = 1_250, UnitCost = 500, LineTotal = 1_250 }]
            };
            Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(tampered));
            Assert.True(new SupportTokenService().IsConfigured);
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"),
                ("scale.mode", "price"), ("scale.value_digits", 5)]);
        }
    }

    [Fact]
    public void Weight_mode_per_kg_price_is_exact_and_deducts_grams()
    {
        Assert.Equal(115_625, ScaleBarcode.WeightLinePrice(1_250, 92_500));
        Assert.Equal(46, ScaleBarcode.WeightLinePrice(500, 92)); // 46.0
        Assert.Equal(93, ScaleBarcode.WeightLinePrice(1, 92_500)); // 92,5 -> 93

        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "SCALE-KG-" + Guid.NewGuid().ToString("N"),
            ScalePlu = "555555",
            Name = "Daging per kg",
            Unit = "gram",
            Stock = 5_000,
            CostPrice = 80,
            SellPrice = 92_500
        };
        products.Save(product);
        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "weight"),
                ("scale.value_digits", 5), (ScaleBarcode.PricePerSetting, "kg")]);
            var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
            new CartDraftRepository().Save(null);
            var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository());
            cashier.ScanText = Ean13("2" + "555555" + "01250");
            cashier.SubmitScan();

            var item = Assert.Single(cashier.Items);
            Assert.Equal(1, item.Qty);
            Assert.Equal(1_250, item.UnitFactor);
            Assert.Equal(115_625, item.LineTotal);

            var sale = new Sale
            {
                Subtotal = 115_625, Total = 115_625, PaidAmount = 115_625, PaymentMethod = "QRIS",
                Items = [new SaleItem
                {
                    ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitFactor = 1_250, UnitName = "1.250 g", UnitPrice = 115_625, UnitCost = 80 * 1_250,
                    LineTotal = 115_625, IsScalePrice = true
                }]
            };
            new SaleRepository().CreateSale(sale);
            Assert.Equal(3_750, products.GetById(product.Id)!.Stock);

            var wrong = new Sale
            {
                Subtotal = 115_000, Total = 115_000, PaidAmount = 115_000, PaymentMethod = "QRIS",
                Items = [new SaleItem
                {
                    ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitFactor = 1_250, UnitName = "1.250 g", UnitPrice = 115_000, UnitCost = 80 * 1_250,
                    LineTotal = 115_000, IsScalePrice = true
                }]
            };
            Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(wrong));
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price"),
                ("scale.value_digits", 5), (ScaleBarcode.PricePerSetting, "gram")]);
        }
    }

    [Fact]
    public void Price_label_on_a_gram_product_enters_the_cart_as_the_weight_it_buys()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var plu = Random.Shared.Next(100_000, 999_999).ToString();
        var product = new Product
        {
            Barcode = "SCALE-CART-" + Guid.NewGuid().ToString("N"), ScalePlu = plu, Name = "Gula curah",
            Unit = "gram", Stock = 10_000, CostPrice = 10, SellPrice = 20
        };
        products.Save(product);
        try
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price"),
                ("scale.value_digits", 5), (ScaleBarcode.PricePerSetting, "gram")]);
            var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
            new CartDraftRepository().Save(null);
            var cashier = new CashierViewModel(products, new SaleRepository(), settings, dialogs,
                new MemberRepository(), new CashDrawerRepository());
            cashier.ScanText = Ean13("2" + plu + "03000");   // Rp3.000 at Rp20/gram = 150 g
            cashier.SubmitScan();

            var item = Assert.Single(cashier.Items);
            Assert.Equal(1, item.Qty);
            Assert.Equal(150, item.UnitFactor);
            Assert.Equal(3_000, item.LineTotal);
        }
        finally
        {
            settings.SetMany([("scale.enabled", true), ("scale.prefix", "2"), ("scale.mode", "price"),
                ("scale.value_digits", 5), (ScaleBarcode.PricePerSetting, "gram")]);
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
