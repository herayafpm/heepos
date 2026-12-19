using System;
using System.Collections.Generic;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class StockOpnameRepositoryTests
{
    private readonly StockOpnameRepository _opnames = new();
    private readonly ProductRepository _products = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private Product NewProduct(long stock)
    {
        var p = new Product { Barcode = $"SO-{_tag}-{Guid.NewGuid().ToString("N")[..6]}", Name = "Opname " + _tag, Unit = "pcs", CostPrice = 500, SellPrice = 1_000, Stock = stock };
        _products.Save(p);
        return p;
    }

    private static StockOpname Draft(params (Product Product, long System, long Physical)[] rows) => new()
    {
        Status = "Draft", Note = "  hitung malam  ",
        Items = [.. rows.Select(r => new StockOpnameItem { ProductId = r.Product.Id, SystemStock = r.System, PhysicalStock = r.Physical })]
    };

    private long StockOf(Product p) => _products.GetById(p.Id)!.Stock;

    [Fact]
    public void Commit_adjusts_only_differing_products_and_numbers_the_document()
    {
        var more = NewProduct(5);
        var same = NewProduct(4);
        var id = _opnames.Commit(new Dictionary<long, long> { [more.Id] = 9, [same.Id] = 4 }, "  akhir bulan ");

        var opname = _opnames.GetById(id)!;
        Assert.Matches($@"^SO-{DateTime.Now:yyyyMMdd}-\d{{4,}}$", opname.Number);
        Assert.Equal("Completed", opname.Status);
        Assert.Equal("akhir bulan", opname.Note);
        Assert.Equal(2, opname.Items.Count);
        Assert.Equal(4, opname.TotalDifference);
        Assert.Equal(9, StockOf(more));
        Assert.Equal(4, StockOf(same));
        Assert.Equal(9, _products.GetBatches(more.Id).Sum(b => b.QtyRemaining));
        Assert.Contains(_opnames.GetAll(status: "Completed"), o => o.Id == id);
    }

    [Fact]
    public void Commit_rejects_empty_negative_and_unknown_inputs_without_side_effects()
    {
        var p = NewProduct(5);
        Assert.Throws<InvalidOperationException>(() => _opnames.Commit(new Dictionary<long, long>(), ""));
        Assert.Throws<InvalidOperationException>(() => _opnames.Commit(new Dictionary<long, long> { [p.Id] = -1 }, ""));
        Assert.Throws<InvalidOperationException>(() => _opnames.Commit(new Dictionary<long, long> { [p.Id] = 1, [long.MaxValue] = 1 }, ""));
        Assert.Equal(5, StockOf(p)); // whole batch rolled back, including the valid first row
        Assert.Null(_opnames.GetById(long.MaxValue));
    }

    [Fact]
    public void Draft_can_be_saved_edited_and_completed_with_revision_checks()
    {
        var p = NewProduct(10);
        var draft = Draft((p, 10, 7));
        _opnames.SaveDraft(draft);

        Assert.True(draft.Id > 0);
        Assert.Equal(0, draft.Revision);
        var loaded = _opnames.GetById(draft.Id)!;
        Assert.Equal("Draft", loaded.Status);
        Assert.Equal("hitung malam", loaded.Note);
        Assert.Equal(-3, Assert.Single(loaded.Items).Difference);
        Assert.Equal(10, StockOf(p)); // a draft never touches stock

        // Edit the draft: revision increments and the rows are replaced.
        draft.Items[0].PhysicalStock = 12;
        _opnames.SaveDraft(draft);
        Assert.Equal(1, draft.Revision);
        Assert.Equal(2, Assert.Single(_opnames.GetById(draft.Id)!.Items).Difference);

        // A stale revision cannot overwrite or complete.
        var stale = Draft((p, 10, 1)); stale.Id = draft.Id; stale.Number = draft.Number; stale.Revision = 0;
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(stale));
        Assert.Throws<InvalidOperationException>(() => _opnames.CompleteDraft(draft.Id, 0));

        _opnames.CompleteDraft(draft.Id, draft.Revision);
        Assert.Equal(12, StockOf(p));
        Assert.Equal("Completed", _opnames.GetById(draft.Id)!.Status);

        // A completed draft is final.
        Assert.Throws<InvalidOperationException>(() => _opnames.CompleteDraft(draft.Id, draft.Revision + 1));
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(draft));
    }

    [Fact]
    public void Completing_a_draft_fails_when_stock_moved_since_it_was_counted()
    {
        var p = NewProduct(10);
        var draft = Draft((p, 10, 8));
        _opnames.SaveDraft(draft);

        _products.AdjustStock(p.Id, -2, "penjualan lain");

        Assert.Throws<InvalidOperationException>(() => _opnames.CompleteDraft(draft.Id, draft.Revision));
        Assert.Equal(8, StockOf(p));
        Assert.Equal("Draft", _opnames.GetById(draft.Id)!.Status);
    }

    [Fact]
    public void Invalid_drafts_are_rejected()
    {
        var p = NewProduct(3);
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(new StockOpname { Status = "Draft" }));
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(new StockOpname { Status = "Completed", Items = Draft((p, 3, 3)).Items }));
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(Draft((p, 3, -1))));
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(Draft((p, 3, 1), (p, 3, 2))));
        var unknown = new StockOpname { Status = "Draft", Items = [new StockOpnameItem { ProductId = long.MaxValue, SystemStock = 1, PhysicalStock = 1 }] };
        Assert.Throws<InvalidOperationException>(() => _opnames.SaveDraft(unknown));
        Assert.Equal(0, unknown.Id);
    }
}
