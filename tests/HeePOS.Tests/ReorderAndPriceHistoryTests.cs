using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ReorderAndPriceHistoryTests
{
    private readonly ReorderRepository _reorder = new();
    private readonly PriceHistoryRepository _history = new();
    private readonly ProductRepository _products = new();
    private readonly SupplierRepository _suppliers = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private Product NewProduct(long stock, long min, long cost = 1_000)
    {
        var p = new Product
        {
            Barcode = $"RO-{_tag}-{Guid.NewGuid().ToString("N")[..6]}", Name = "Reorder " + _tag, Unit = "pcs",
            CostPrice = cost, SellPrice = cost + 500, Stock = stock, MinStock = min
        };
        _products.Save(p);
        return p;
    }

    private Supplier NewSupplier()
    {
        var s = new Supplier { Name = "Pemasok RO " + _tag + Guid.NewGuid().ToString("N")[..4] };
        _suppliers.Save(s);
        return s;
    }

    private ReorderSuggestion Suggestion(Product p, int multiplier = 2)
        => _reorder.GetAll(p.Barcode, multiplier).Single(r => r.ProductId == p.Id);

    [Fact]
    public void Suggests_only_active_low_stock_products_up_to_the_target()
    {
        var low = NewProduct(stock: 3, min: 5);
        var fine = NewProduct(stock: 6, min: 5);

        var s = Suggestion(low);
        Assert.Equal(10, s.Target);          // min 5 × multiplier 2
        Assert.Equal(7, s.SuggestedQty);     // 10 − stock 3
        Assert.Equal(0, s.Incoming);
        Assert.Equal(1_000, s.UnitCost);
        Assert.Equal(17, Suggestion(low, 4).SuggestedQty);  // 5 × 4 − 3

        Assert.Empty(_reorder.GetAll(fine.Barcode));
        Assert.Throws<InvalidOperationException>(() => _reorder.GetAll("", multiplier: 0));
        Assert.Throws<InvalidOperationException>(() => _reorder.GetAll("", multiplier: 11));
        Assert.Throws<InvalidOperationException>(() => _reorder.GetAll("", offset: -1));
    }

    [Fact]
    public void Creating_a_draft_counts_as_incoming_so_the_next_suggestion_shrinks()
    {
        var product = NewProduct(stock: 2, min: 5);
        var supplier = NewSupplier();
        var snapshot = Suggestion(product);
        Assert.Equal(8, snapshot.SuggestedQty);

        var po = _reorder.CreateDraft(supplier.Id, [new ReorderRequest(snapshot, 8)], 2, "uji");

        Assert.Equal("Draft", po.Status);
        Assert.StartsWith("Saran belanja ulang.", po.Note);
        var saved = new PurchaseOrderRepository().GetById(po.Id)!;
        var line = Assert.Single(saved.Items);
        Assert.Equal(8, line.Qty);
        Assert.Equal(1_000, line.UnitCost);

        var next = Suggestion(product);
        Assert.Equal(8, next.Incoming);
        Assert.Equal(0, next.SuggestedQty);
    }

    [Fact]
    public void Stale_snapshots_and_invalid_requests_are_rejected_without_creating_a_draft()
    {
        var product = NewProduct(stock: 2, min: 5);
        var supplier = NewSupplier();
        var snapshot = Suggestion(product);

        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id, [], 2, ""));
        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id, [new ReorderRequest(snapshot, 0)], 2, ""));
        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id,
            [new ReorderRequest(snapshot, 1), new ReorderRequest(snapshot, 2)], 2, ""));
        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id, [new ReorderRequest(snapshot, 1)], 0, ""));

        // Stock changes after the suggestion was loaded → snapshot is stale.
        _products.AdjustStock(product.Id, 1, "uji");
        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id, [new ReorderRequest(snapshot, 1)], 2, ""));

        // Once the product is no longer low-stock the suggestion disappears and a draft is refused.
        _products.AdjustStock(product.Id, 10, "uji");
        Assert.Empty(_reorder.GetAll(product.Barcode));
        Assert.Throws<InvalidOperationException>(() => _reorder.CreateDraft(supplier.Id, [new ReorderRequest(snapshot, 1)], 2, ""));
        Assert.DoesNotContain(new PurchaseOrderRepository().GetAll(DateTime.Today, DateTime.Today), o => o.SupplierId == supplier.Id);
    }

    [Fact]
    public void Price_history_records_creation_then_only_real_changes_newest_first()
    {
        var product = NewProduct(stock: 1, min: 0, cost: 1_000);

        var created = Assert.Single(_history.GetPage(product.Id));
        Assert.Equal("Created", created.Kind);
        Assert.Null(created.OldCost);
        Assert.Equal(1_000, created.NewCost);
        Assert.Equal(1_500, created.NewSell);

        // Saving without price change adds nothing.
        var same = _products.GetById(product.Id)!;
        same.Name = "Nama lain";
        _products.Save(same);
        Assert.Single(_history.GetPage(product.Id));

        var changed = _products.GetById(product.Id)!;
        changed.SellPrice = 2_000;
        _products.Save(changed);

        var rows = _history.GetPage(product.Id);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1_500, rows[0].OldSell);
        Assert.Equal(2_000, rows[0].NewSell);
        Assert.Equal("Created", rows[1].Kind);
        Assert.Single(_history.GetPage(product.Id, offset: 0, limit: 1));
        Assert.Empty(_history.GetPage(long.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => _history.GetPage(product.Id, limit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _history.GetPage(product.Id, offset: -1));
    }
}
