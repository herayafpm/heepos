using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ReportsReceivingShortcutTests
{
    private readonly ProductRepository _products = new();
    private readonly ProductUnitRepository _units = new();

    private (Product Product, ProductUnit Pack) NewProductWithPack()
    {
        var product = new Product
        {
            Barcode = "GUDANG-" + Guid.NewGuid().ToString("N"),
            Name = "Gudang " + Guid.NewGuid().ToString("N"),
            Stock = 0, CostPrice = 0, SellPrice = 3_000,
        };
        _products.Save(product);
        var pack = new ProductUnit
        {
            ProductId = product.Id, Name = "dus", Barcode = "DUS-" + Guid.NewGuid().ToString("N"),
            Factor = 12, SellPrice = 30_000,
        };
        _units.Save(pack);
        return (product, pack);
    }

    [Fact]
    public void Receiving_packs_adds_base_stock_and_cost_per_base_unit()
    {
        var (product, pack) = NewProductWithPack();
        Assert.Equal(pack.Id, _products.GetByBarcode(pack.Barcode)!.SaleUnit!.Id);

        _products.ReceiveGoods([new GoodsReceiptLine(product.Id, pack.Id, 12, 3, 24_000, null)], "Pemasok Uji");

        var saved = _products.GetById(product.Id)!;
        Assert.Equal(36, saved.Stock);
        Assert.Equal(2_000, saved.CostPrice);
    }

    [Fact]
    public void Receiving_is_atomic_when_one_line_is_invalid()
    {
        var (product, pack) = NewProductWithPack();

        Assert.Throws<InvalidOperationException>(() => _products.ReceiveGoods(
        [
            new GoodsReceiptLine(product.Id, pack.Id, 12, 1, 24_000, null),
            new GoodsReceiptLine(product.Id, pack.Id, 10, 1, 24_000, null),
        ], ""));

        Assert.Equal(0, _products.GetById(product.Id)!.Stock);
    }

    [Theory]
    [InlineData(OperationalReportKind.BestSellers)]
    [InlineData(OperationalReportKind.Categories)]
    [InlineData(OperationalReportKind.Hourly)]
    [InlineData(OperationalReportKind.Weekday)]
    public void New_sales_reports_load(OperationalReportKind kind)
    {
        var report = new OperationalReportRepository().Load(kind, DateTime.Today.AddDays(-30), DateTime.Today);

        Assert.False(string.IsNullOrWhiteSpace(report.Title));
        Assert.False(string.IsNullOrWhiteSpace(report.Body));
    }

    [Fact]
    public void Shortcut_accepts_function_keys_and_rejects_typing_keys()
    {
        Assert.Equal("F5", Shortcuts.FromKey(Key.F5, ModifierKeys.None));
        Assert.Equal("Ctrl+B", Shortcuts.FromKey(Key.B, ModifierKeys.Control));
        Assert.Null(Shortcuts.FromKey(Key.B, ModifierKeys.None));
        Assert.False(Shortcuts.IsAllowed("Ctrl+V"));
        Assert.False(Shortcuts.IsAllowed("Alt+F4"));
    }

    [Fact]
    public void Saved_shortcuts_are_loaded_and_duplicates_are_rejected()
    {
        var settings = new SettingsRepository();
        var values = Shortcuts.Actions.ToDictionary(a => a, Shortcuts.DefaultOf);
        try
        {
            values[ShortcutAction.Payment] = "F12";
            Shortcuts.Save(settings, values);
            Assert.Equal("F12", Shortcuts.Load(settings)[ShortcutAction.Payment]);

            values[ShortcutAction.PriceCheck] = "F12";
            Assert.Throws<InvalidOperationException>(() => Shortcuts.Save(settings, values));
        }
        finally
        {
            Shortcuts.Save(settings, Shortcuts.Actions.ToDictionary(a => a, Shortcuts.DefaultOf));
        }
    }
}
