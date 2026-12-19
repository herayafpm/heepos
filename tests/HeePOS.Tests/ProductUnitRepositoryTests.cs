using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ProductUnitRepositoryTests
{
    private readonly ProductRepository _products = new();
    private readonly ProductUnitRepository _units = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private Product NewProduct(long cost = 1_000)
    {
        var product = new Product
        {
            Barcode = "PU-" + _tag + Guid.NewGuid().ToString("N")[..6], Name = "Unit uji", Unit = "pcs",
            CostPrice = cost, SellPrice = cost + 500, Stock = 0
        };
        _products.Save(product);
        return product;
    }

    private ProductUnit Unit(Product product, string name = "dus", long factor = 12, long price = 10_000, string barcode = "")
        => new() { ProductId = product.Id, Name = name, Factor = factor, SellPrice = price, Barcode = barcode };

    [Fact]
    public void Saved_unit_round_trips_and_is_listed_by_conversion_factor()
    {
        var product = NewProduct();
        var dus = Unit(product, "dus", 12); _units.Save(dus);
        var pack = Unit(product, "pak", 6); _units.Save(pack);

        Assert.True(dus.Id > 0);
        Assert.Equal(["pak", "dus"], _units.GetAll(product.Id).Select(u => u.Name).ToArray());
        var loaded = _units.Get(dus.Id)!;
        Assert.Equal(12, loaded.Factor);
        Assert.Equal(10_000, loaded.SellPrice);
        Assert.True(loaded.IsActive);
        Assert.Contains("isi 12", loaded.ConversionLabel);
        Assert.Null(_units.Get(long.MaxValue));
    }

    [Fact]
    public void Invalid_units_are_rejected()
    {
        var product = NewProduct();
        void Rejects(ProductUnit unit) => Assert.Throws<InvalidOperationException>(() => _units.Save(unit));

        Rejects(Unit(product, factor: 0));
        Rejects(Unit(product, factor: 1_000_000_001));
        Rejects(Unit(product, price: -1));
        Rejects(Unit(product, name: "  "));
        Rejects(Unit(product, name: new string('u', 41)));
        Rejects(Unit(product, barcode: new string('9', 101)));
        Rejects(Unit(product, name: "PCS"));                     // same as the base unit, ignoring case
        Rejects(new ProductUnit { ProductId = long.MaxValue, Name = "dus", Factor = 2 });
        Assert.Throws<OverflowException>(() =>
            _units.Save(Unit(NewProduct(cost: long.MaxValue / 2), factor: 1_000))); // cost x factor overflows
        Assert.Empty(_units.GetAll(product.Id, includeInactive: true));
    }

    [Fact]
    public void Duplicate_names_and_barcodes_are_refused_by_the_database()
    {
        var product = NewProduct();
        _units.Save(Unit(product, "dus", 12, barcode: "UB-" + _tag));

        Assert.ThrowsAny<Exception>(() => _units.Save(Unit(product, "DUS", 24)));            // name, ignoring case
        Assert.ThrowsAny<Exception>(() => _units.Save(Unit(product, "box", 24, barcode: "UB-" + _tag)));
        Assert.ThrowsAny<Exception>(() => _units.Save(Unit(product, "kotak", 24, barcode: product.Barcode)));
    }

    [Fact]
    public void Update_and_deactivate_apply_only_to_the_owning_product()
    {
        var product = NewProduct();
        var other = NewProduct();
        var unit = Unit(product); _units.Save(unit);

        unit.SellPrice = 11_000; unit.Factor = 10;
        _units.Save(unit);
        Assert.Equal(11_000, _units.Get(unit.Id)!.SellPrice);
        Assert.Equal(10, _units.Get(unit.Id)!.Factor);

        unit.IsActive = false;
        _units.Save(unit);
        Assert.Empty(_units.GetAll(product.Id));
        Assert.Single(_units.GetAll(product.Id, includeInactive: true));
        Assert.Contains("nonaktif", _units.Get(unit.Id)!.Label);

        var foreign = new ProductUnit { Id = unit.Id, ProductId = other.Id, Name = "dus", Factor = 3 };
        Assert.Throws<InvalidOperationException>(() => _units.Save(foreign));
        Assert.Equal(10, _units.Get(unit.Id)!.Factor);
    }

    [Fact]
    public void Base_unit_cannot_be_renamed_once_the_product_has_conversion_units()
    {
        var product = NewProduct();
        _units.Save(Unit(product));

        var edited = _products.GetById(product.Id)!;
        edited.Unit = "botol";
        Assert.ThrowsAny<Exception>(() => _products.Save(edited));
        Assert.Equal("pcs", _products.GetById(product.Id)!.Unit);
    }

    [Fact]
    public void Validate_checks_unit_identity_factor_and_price()
    {
        var product = NewProduct();
        var unit = Unit(product, "dus", 12, 10_000); _units.Save(unit);
        var baseProduct = _products.GetById(product.Id)!;
        var anotherProduct = _products.GetById(NewProduct().Id)!; // created before the transaction holds the write lock

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        ProductUnitRepository.Validate(conn, tx, baseProduct, unit.Id, 12, "dus", 10_000);   // matches
        ProductUnitRepository.Validate(conn, tx, baseProduct, null, 1, "pcs", baseProduct.SellPrice);

        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, unit.Id, 24, "dus"));
        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, unit.Id, 12, "box"));
        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, unit.Id, 12, "dus", 9_999));
        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, long.MaxValue, 12, "dus"));
        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, null, 2, "pcs"));
        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, baseProduct, null, 1, "pcs", baseProduct.SellPrice + 1));

        Assert.Throws<InvalidOperationException>(() => ProductUnitRepository.Validate(conn, tx, anotherProduct, unit.Id, 12, "dus"));
    }
}
