using System;
using System.Collections.Generic;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class StockBatchLedgerTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");

    public StockBatchLedgerTests()
    {
        _conn.Open();
        Exec("""
            CREATE TABLE product_batches(
                id INTEGER PRIMARY KEY AUTOINCREMENT, product_id INTEGER NOT NULL, expiry_date TEXT NULL,
                qty_remaining INTEGER NOT NULL, unit_cost INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL);
            CREATE TABLE sale_item_batches(
                id INTEGER PRIMARY KEY AUTOINCREMENT, sale_item_id INTEGER NOT NULL, batch_id INTEGER NOT NULL,
                qty INTEGER NOT NULL CHECK(qty > 0));
            """);
    }

    public void Dispose() => _conn.Dispose();

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private long Remaining(long batchId)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT qty_remaining FROM product_batches WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", batchId);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private long BatchCount()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM product_batches";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>Seeds product 1 with batches 1..4: A exp 2026-06, B exp 2026-03, C no expiry, D exp 2026-03.</summary>
    private void SeedFefo(SqliteTransaction tx)
    {
        StockBatchLedger.Add(_conn, tx, 1, 5, 100, new DateTime(2026, 6, 1));
        StockBatchLedger.Add(_conn, tx, 1, 5, 100, new DateTime(2026, 3, 1));
        StockBatchLedger.Add(_conn, tx, 1, 5, 100);
        StockBatchLedger.Add(_conn, tx, 1, 5, 100, new DateTime(2026, 3, 1));
    }

    [Fact]
    public void Add_stores_batch_with_expiry_and_ignores_non_positive_quantities()
    {
        using var tx = _conn.BeginTransaction();
        var id = StockBatchLedger.Add(_conn, tx, 1, 12, 250, new DateTime(2026, 9, 30));
        Assert.True(id > 0);
        Assert.Equal(0, StockBatchLedger.Add(_conn, tx, 1, 0, 250));
        Assert.Equal(0, StockBatchLedger.Add(_conn, tx, 1, -3, 250));
        tx.Commit();

        Assert.Equal(1, BatchCount());
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT expiry_date, qty_remaining, unit_cost FROM product_batches WHERE id=" + id;
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("2026-09-30", reader.GetString(0));
        Assert.Equal(12, reader.GetInt64(1));
        Assert.Equal(250, reader.GetInt64(2));
    }

    [Fact]
    public void Take_consumes_earliest_expiry_first_then_oldest_batch_and_no_expiry_last()
    {
        using var tx = _conn.BeginTransaction();
        SeedFefo(tx);

        var taken = StockBatchLedger.Take(_conn, tx, 1, 7);
        Assert.Equal([new BatchTake(2, 5), new BatchTake(4, 2)], taken);
        Assert.Equal(0, Remaining(2));
        Assert.Equal(3, Remaining(4));
        Assert.Equal(5, Remaining(1));
        Assert.Equal(5, Remaining(3));

        // Next sale continues with the rest of D, then A (June), and only then the no-expiry batch.
        var next = StockBatchLedger.Take(_conn, tx, 1, 10);
        Assert.Equal([new BatchTake(4, 3), new BatchTake(1, 5), new BatchTake(3, 2)], next);
    }

    [Fact]
    public void Take_ignores_other_products_empty_batches_and_zero_quantity()
    {
        using var tx = _conn.BeginTransaction();
        var other = StockBatchLedger.Add(_conn, tx, 2, 50, 100, new DateTime(2026, 1, 1));
        var empty = StockBatchLedger.Add(_conn, tx, 1, 1, 100, new DateTime(2026, 1, 1));
        StockBatchLedger.Take(_conn, tx, 1, 1); // empties the batch
        var usable = StockBatchLedger.Add(_conn, tx, 1, 4, 100, new DateTime(2026, 12, 1));

        Assert.Empty(StockBatchLedger.Take(_conn, tx, 1, 0));
        var taken = StockBatchLedger.Take(_conn, tx, 1, 3);
        Assert.Equal([new BatchTake(usable, 3)], taken);
        Assert.Equal(50, Remaining(other));
        Assert.Equal(0, Remaining(empty));
    }

    [Fact]
    public void Take_beyond_available_stock_fails_and_rolls_back_cleanly()
    {
        using (var seed = _conn.BeginTransaction())
        {
            SeedFefo(seed);
            seed.Commit();
        }

        using var tx = _conn.BeginTransaction();
        var error = Assert.Throws<InvalidOperationException>(() => StockBatchLedger.Take(_conn, tx, 1, 21));
        Assert.Contains("Saldo batch", error.Message);
        tx.Rollback();

        Assert.Equal([5L, 5L, 5L, 5L], Enumerable.Range(1, 4).Select(i => Remaining(i)).ToArray());
    }

    [Fact]
    public void Adjust_adds_a_batch_at_product_cost_or_takes_stock_and_ignores_zero()
    {
        var product = new Product { Id = 1, CostPrice = 275 };
        using var tx = _conn.BeginTransaction();
        StockBatchLedger.Add(_conn, tx, 1, 10, 100, new DateTime(2026, 5, 1));

        StockBatchLedger.Adjust(_conn, tx, product, 0);
        Assert.Equal(1, BatchCount());

        StockBatchLedger.Adjust(_conn, tx, product, 6);
        Assert.Equal(2, BatchCount());
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT unit_cost, expiry_date FROM product_batches WHERE id=2";
            using var reader = cmd.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(275, reader.GetInt64(0));
            Assert.True(reader.IsDBNull(1));
        }

        StockBatchLedger.Adjust(_conn, tx, product, -4);
        Assert.Equal(6, Remaining(1));
        Assert.Equal(6, Remaining(2));
    }

    [Fact]
    public void Restore_returns_units_to_their_original_batches_respecting_earlier_returns()
    {
        using var tx = _conn.BeginTransaction();
        SeedFefo(tx);
        var taken = StockBatchLedger.Take(_conn, tx, 1, 7); // B:5, D:2
        StockBatchLedger.SaveAllocation(_conn, tx, 10, taken);
        var item = new SaleItem { Id = 10, ProductId = 1, Qty = 7, UnitFactor = 1, UnitCost = 300 };

        StockBatchLedger.Restore(_conn, tx, item, 3);
        Assert.Equal(3, Remaining(2));
        Assert.Equal(3, Remaining(4)); // D untouched at its post-sale balance

        item.ReturnedQty = 3;
        StockBatchLedger.Restore(_conn, tx, item, 4);
        Assert.Equal(5, Remaining(2));
        Assert.Equal(5, Remaining(4));
        Assert.Equal(4, BatchCount()); // no synthetic batch was needed
    }

    [Fact]
    public void Restore_scales_by_unit_factor()
    {
        using var tx = _conn.BeginTransaction();
        var batch = StockBatchLedger.Add(_conn, tx, 1, 30, 10, new DateTime(2026, 4, 1));
        var taken = StockBatchLedger.Take(_conn, tx, 1, 25);
        StockBatchLedger.SaveAllocation(_conn, tx, 11, taken);
        var item = new SaleItem { Id = 11, ProductId = 1, Qty = 5, UnitFactor = 5, UnitCost = 50 };

        StockBatchLedger.Restore(_conn, tx, item, 2); // 2 packs x 5 base units
        Assert.Equal(15, Remaining(batch));
    }

    [Fact]
    public void Restore_of_legacy_sale_without_allocation_creates_undated_batch_at_unit_cost()
    {
        using var tx = _conn.BeginTransaction();
        var item = new SaleItem { Id = 12, ProductId = 7, Qty = 2, UnitFactor = 3, UnitCost = 300 };

        StockBatchLedger.Restore(_conn, tx, item, 2);

        using var cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT qty_remaining, unit_cost, expiry_date FROM product_batches WHERE product_id=7";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(6, reader.GetInt64(0));
        Assert.Equal(100, reader.GetInt64(1));
        Assert.True(reader.IsDBNull(2));
        Assert.False(reader.Read());
    }

    [Fact]
    public void Save_allocation_records_each_batch_taken()
    {
        using var tx = _conn.BeginTransaction();
        StockBatchLedger.SaveAllocation(_conn, tx, 99, new List<BatchTake> { new(3, 4), new(8, 1) });
        tx.Commit();

        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT batch_id, qty FROM sale_item_batches WHERE sale_item_id=99 ORDER BY id";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read()); Assert.Equal((3L, 4L), (reader.GetInt64(0), reader.GetInt64(1)));
        Assert.True(reader.Read()); Assert.Equal((8L, 1L), (reader.GetInt64(0), reader.GetInt64(1)));
        Assert.False(reader.Read());
    }
}
