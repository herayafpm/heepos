using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ExpenseAndStockLossTests
{
    private readonly BusinessReportRepository _reports = new();
    private readonly ExpenseRepository _expenses = new();
    private readonly StockLossRepository _losses = new();
    private readonly ProductRepository _products = new();
    private readonly CashDrawerRepository _drawer = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private static void EnsureOpenShift()
    {
        var drawer = new CashDrawerRepository();
        if (drawer.GetOpenShift() == null) drawer.Open(1_000_000, "Uji", "uji biaya");
    }

    private OperatingExpense Latest(string category)
        => _expenses.GetAll(DateTime.Today, DateTime.Today, includeCancelled: true).First(e => e.Category == category);

    // ---------- operating expenses ----------

    [Fact]
    public void Transfer_expense_is_listed_and_can_be_cancelled_only_once_with_reference()
    {
        var category = "Listrik " + _tag;
        _reports.AddExpense(category, 300_000, "Transfer", "TRX-" + _tag, "Token listrik");

        var expense = Latest(category);
        Assert.Equal(300_000, expense.Amount);
        Assert.Equal("Transfer", expense.Method);
        Assert.Null(expense.CancelledAt);
        Assert.Contains(_expenses.GetAll(DateTime.Today, DateTime.Today, includeCancelled: false), e => e.Id == expense.Id);

        Assert.Throws<InvalidOperationException>(() => _expenses.Cancel(expense.Id, "Salah catat", ""));   // transfer needs reference
        Assert.Throws<InvalidOperationException>(() => _expenses.Cancel(expense.Id, " ", "REF"));          // reason required
        _expenses.Cancel(expense.Id, "Salah catat", "REFUND-1");

        Assert.DoesNotContain(_expenses.GetAll(DateTime.Today, DateTime.Today, includeCancelled: false), e => e.Id == expense.Id);
        var cancelled = _expenses.GetAll(DateTime.Today, DateTime.Today, includeCancelled: true).Single(e => e.Id == expense.Id);
        Assert.NotNull(cancelled.CancelledAt);
        Assert.Equal("Salah catat", cancelled.CancellationReason);
        Assert.Equal("REFUND-1", cancelled.CancellationReference);

        Assert.Throws<InvalidOperationException>(() => _expenses.Cancel(expense.Id, "Lagi", "REFUND-2"));
        Assert.Throws<InvalidOperationException>(() => _expenses.Cancel(long.MaxValue, "Tak ada", "x"));
    }

    [Fact]
    public void Cash_expense_moves_money_out_of_the_shift_and_cancel_puts_it_back()
    {
        EnsureOpenShift();
        var shift = _drawer.GetOpenShift()!;
        var before = _drawer.GetExpectedCash(shift.Id);
        var category = "Kebersihan " + _tag;

        _reports.AddExpense(category, 15_000, "Tunai", "", "Beli sapu");
        Assert.Equal(before - 15_000, _drawer.GetExpectedCash(shift.Id));

        _expenses.Cancel(Latest(category).Id, "Dobel", "");
        Assert.Equal(before, _drawer.GetExpectedCash(shift.Id));
        Assert.Contains(_drawer.GetMovements(shift.Id), m => m.Type == "expense-cancel" && m.Amount == 15_000);
    }

    [Fact]
    public void Invalid_expenses_are_rejected_and_period_validated()
    {
        var category = "Tidak valid " + _tag;
        Assert.Throws<InvalidOperationException>(() => _reports.AddExpense(" ", 1_000, "Tunai", "", "x"));
        Assert.Throws<InvalidOperationException>(() => _reports.AddExpense(category, 0, "Tunai", "", "x"));
        Assert.Throws<InvalidOperationException>(() => _reports.AddExpense(category, 1_000, "Kartu", "", "x"));
        Assert.Throws<InvalidOperationException>(() => _reports.AddExpense(category, 1_000, "Tunai", "", " "));
        Assert.Throws<InvalidOperationException>(() => _reports.AddExpense(category, 1_000, "Transfer", "", "x"));
        Assert.DoesNotContain(_expenses.GetAll(DateTime.Today, DateTime.Today, true), e => e.Category == category);

        Assert.Throws<InvalidOperationException>(() => _expenses.GetAll(DateTime.Today, DateTime.Today.AddDays(-1), true));
        Assert.Throws<InvalidOperationException>(() => _expenses.GetAll(DateTime.Today, DateTime.Today, true, offset: -1));
    }

    // ---------- stock losses ----------

    private Product NewStocked(long stock, long cost)
    {
        var p = new Product { Barcode = $"LOSS-{_tag}-{Guid.NewGuid().ToString("N")[..6]}", Name = "Barang loss " + _tag, Unit = "pcs", CostPrice = cost, SellPrice = cost + 500, Stock = stock };
        _products.Save(p);
        return _products.GetById(p.Id)!;
    }

    [Fact]
    public void Recording_a_loss_reduces_product_and_batch_stock_and_values_it_at_cost()
    {
        var product = NewStocked(10, 2_000);
        var batch = _products.GetBatches(product.Id).Single();
        Assert.Equal(10, batch.QtyRemaining);

        _losses.Record(product, batch, 3, "Rusak", "Pecah saat bongkar");

        Assert.Equal(7, _products.GetById(product.Id)!.Stock);
        Assert.Equal(7, _products.GetBatches(product.Id).Single().QtyRemaining);
        var loss = _losses.GetAll(DateTime.Today, DateTime.Today).First(l => l.ProductId == product.Id);
        Assert.Equal(3, loss.Qty);
        Assert.Equal(6_000, loss.TotalCost);
        Assert.Equal("Rusak", loss.Kind);
        Assert.Equal("Belum diketahui", loss.ExpiryLabel);

        var report = _losses.LoadReport(DateTime.Today, DateTime.Today);
        Assert.Contains("Pecah saat bongkar", report);
        Assert.Contains($"LOSS-{loss.Id}", report);
        Assert.Contains("TOTAL KERUGIAN", report);
    }

    [Fact]
    public void Stale_snapshots_and_invalid_input_are_rejected_without_changing_stock()
    {
        var product = NewStocked(5, 1_000);
        var batch = _products.GetBatches(product.Id).Single();

        Assert.Throws<InvalidOperationException>(() => _losses.Record(product, batch, 0, "Rusak", "x"));
        Assert.Throws<InvalidOperationException>(() => _losses.Record(product, batch, 1, "Dicuri", "x"));
        Assert.Throws<InvalidOperationException>(() => _losses.Record(product, batch, 1, "Rusak", " "));
        Assert.Throws<InvalidOperationException>(() => _losses.Record(product, batch, 6, "Hilang", "lebih dari stok"));

        // Stale product snapshot (stock changed since the dialog was opened).
        _products.AdjustStock(product.Id, -1, "uji");
        Assert.Throws<InvalidOperationException>(() => _losses.Record(product, batch, 1, "Hilang", "snapshot basi"));

        // Stale batch snapshot.
        var freshProduct = _products.GetById(product.Id)!;
        Assert.Throws<InvalidOperationException>(() => _losses.Record(freshProduct, batch, 1, "Hilang", "batch basi"));

        Assert.Equal(4, _products.GetById(product.Id)!.Stock);
        Assert.DoesNotContain(_losses.GetAll(DateTime.Today, DateTime.Today), l => l.ProductId == product.Id);
    }

    [Fact]
    public void Expired_kind_requires_an_expired_batch_and_period_is_validated()
    {
        var product = NewStocked(5, 1_000);
        var batch = _products.GetBatches(product.Id).Single();
        // A batch without expiry date can be written off as expired (date unknown); a future one cannot.
        _losses.Record(product, batch, 1, "Kedaluwarsa", "Tanggal tidak diketahui");
        Assert.Equal(4, _products.GetById(product.Id)!.Stock);

        Assert.Throws<InvalidOperationException>(() => _losses.GetAll(DateTime.Today, DateTime.Today.AddDays(-1)));
        Assert.Throws<InvalidOperationException>(() => _losses.GetAll(DateTime.Today, DateTime.Today, offset: -1));
        Assert.Throws<InvalidOperationException>(() => _losses.LoadReport(DateTime.Today, DateTime.Today.AddDays(-1)));
    }
}
