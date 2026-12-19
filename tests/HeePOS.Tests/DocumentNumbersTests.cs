using System;
using HeePOS.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class DocumentNumbersTests
{
    private static SqliteConnection Open(params string[] salesNumbers)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        foreach (var table in new[] { "sales", "purchase_orders", "stock_opnames", "supplier_invoices", "supplier_returns" })
        {
            using var create = conn.CreateCommand();
            create.CommandText = $"CREATE TABLE {table}(number TEXT)";
            create.ExecuteNonQuery();
        }
        foreach (var number in salesNumbers)
        {
            using var insert = conn.CreateCommand();
            insert.CommandText = "INSERT INTO sales(number) VALUES($n)";
            insert.Parameters.AddWithValue("$n", number);
            insert.ExecuteNonQuery();
        }
        return conn;
    }

    private static string Next(SqliteConnection conn, string kind = "INV")
    {
        using var tx = conn.BeginTransaction();
        return DocumentNumbers.Next(conn, tx, kind, new DateTime(2026, 1, 1));
    }

    [Fact]
    public void First_number_of_the_day_is_0001()
    {
        using var conn = Open();
        Assert.Equal("INV-20260101-0001", Next(conn));
    }

    [Fact]
    public void Continues_numerically_not_alphabetically()
    {
        using var conn = Open("INV-20260101-0001", "INV-20260101-0009", "INV-20260101-0002");
        Assert.Equal("INV-20260101-0010", Next(conn));
    }

    [Fact]
    public void Continues_past_9999_without_wrapping()
    {
        using var conn = Open("INV-20260101-9999", "INV-20260101-10000");
        Assert.Equal("INV-20260101-10001", Next(conn));
    }

    [Fact]
    public void Ignores_other_days_and_non_numeric_suffixes()
    {
        using var conn = Open("INV-20251231-0500", "INV-20260101-00AB", "INV-20260101-0003");
        Assert.Equal("INV-20260101-0004", Next(conn));
    }

    [Fact]
    public void Each_document_kind_uses_its_own_table_and_prefix()
    {
        using var conn = Open("INV-20260101-0007");
        Assert.Equal("PO-20260101-0001", Next(conn, "PO"));
        Assert.Equal("SO-20260101-0001", Next(conn, "SO"));
        Assert.Equal("BILL-20260101-0001", Next(conn, "BILL"));
        Assert.Equal("PR-20260101-0001", Next(conn, "PR"));
    }

    [Fact]
    public void Unknown_kind_is_rejected()
    {
        using var conn = Open();
        Assert.Throws<ArgumentException>(() => Next(conn, "X; DROP TABLE sales"));
    }
}
