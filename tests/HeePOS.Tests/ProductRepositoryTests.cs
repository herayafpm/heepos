using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ProductRepositoryTests
{
    private readonly ProductRepository _products = new();
    private readonly string _tag = "KAT-" + Guid.NewGuid().ToString("N")[..10];

    private Product Save(string suffix, string category = "")
    {
        var product = new Product
        {
            Barcode = _tag + "-B-" + suffix,
            Name = _tag + " " + suffix,
            Category = category,
            SellPrice = 1_000,
            CostPrice = 500
        };
        _products.Save(product);
        return product;
    }

    private static void Deactivate(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE products SET is_active = 0 WHERE id = $id";
        cmd.AddParam("$id", id);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    [Fact]
    public void Catalog_filters_active_inactive_query_and_pagination_without_changing_order()
    {
        var lower = Save("alpha", _tag);
        var upper = Save("Bravo", _tag);
        var inactive = Save("charlie", _tag);
        Deactivate(inactive.Id);
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO product_units(product_id,name,barcode,factor,sell_price,is_active) VALUES($p,'dus',$b,12,12000,1)";
            cmd.AddParam("$p", lower.Id);
            cmd.AddParam("$b", "UNIT-" + _tag);
            cmd.ExecuteNonQuery();
        }

        var active = _products.GetAll(query: _tag.ToLowerInvariant(), limit: 10);
        Assert.Equal([lower.Id, upper.Id], active.Select(product => product.Id).ToArray());

        var all = _products.GetAll(includeInactive: true, query: _tag, limit: 10);
        Assert.Equal([lower.Id, upper.Id, inactive.Id], all.Select(product => product.Id).ToArray());

        var page = _products.GetAll(includeInactive: true, query: _tag, limit: 1, offset: 1);
        Assert.Equal(upper.Id, Assert.Single(page).Id);

        var byUnitBarcode = _products.GetAll(query: "unit-" + _tag, limit: 10);
        Assert.Equal(lower.Id, Assert.Single(byUnitBarcode).Id);

        var literal = _products.GetAll(query: "%_", limit: 1000);
        Assert.DoesNotContain(literal, product => product.Id == lower.Id || product.Id == upper.Id || product.Id == inactive.Id);

        var emptyQuery = _products.GetAll(limit: 5);
        Assert.All(emptyQuery, product => Assert.True(product.IsActive));
        Assert.All(emptyQuery.Zip(emptyQuery.Skip(1)),
            pair => Assert.True(string.Compare(pair.First.Name, pair.Second.Name, StringComparison.OrdinalIgnoreCase) <= 0));

        Assert.DoesNotContain(_products.Search(_tag, 20), product => product.Id == inactive.Id);
        Assert.Contains(_products.Search("unit-" + _tag, 20), product => product.Id == lower.Id);
    }

    [Fact]
    public void Schema_creates_catalog_order_indexes()
    {
        using var conn = Db.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'products'";
            var names = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
            Assert.Contains("ix_products_catalog", names);
            Assert.Contains("ix_products_active_catalog", names);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "EXPLAIN QUERY PLAN SELECT * FROM products WHERE is_active = 1 ORDER BY name COLLATE NOCASE, id LIMIT 101 OFFSET 50";
            var plan = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) plan.Add(reader.GetString(3));
            Assert.Contains(plan, line => line.Contains("ix_products_active_catalog", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void GetAll_and_Search_honor_cancellation_before_reading()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() => _products.GetAll(cancellation: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => _products.GetAll(query: "x", cancellation: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => _products.Search("x", cancellation: canceled.Token));
    }
}
