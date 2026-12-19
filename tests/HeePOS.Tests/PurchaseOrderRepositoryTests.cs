using System;
using System.Collections.Generic;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class PurchaseOrderRepositoryTests
{
    private readonly PurchaseOrderRepository _orders = new();
    private readonly ProductRepository _products = new();
    private readonly SupplierRepository _suppliers = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private Supplier NewSupplier()
    {
        var supplier = new Supplier { Name = "Pemasok " + _tag + Guid.NewGuid().ToString("N")[..4] };
        _suppliers.Save(supplier);
        return supplier;
    }

    private Product NewProduct(long stock = 0, long cost = 0, string suffix = "")
    {
        var product = new Product
        {
            Barcode = $"PO-{_tag}-{suffix}{Guid.NewGuid().ToString("N")[..6]}",
            Name = "Barang " + suffix, Unit = "pcs", CostPrice = cost, SellPrice = cost + 500, Stock = stock
        };
        _products.Save(product);
        return product;
    }

    private static PurchaseOrderItem Line(Product product, long qty, long cost)
        => new() { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = qty, UnitCost = cost };

    private PurchaseOrder Draft(Supplier supplier, params PurchaseOrderItem[] lines)
    {
        var po = new PurchaseOrder { SupplierId = supplier.Id, OrderDate = DateTime.Now, Note = "  uji  ", Items = [.. lines] };
        _orders.Save(po);
        return po;
    }

    private long StockOf(Product product) => _products.GetById(product.Id)!.Stock;
    private long CostOf(Product product) => _products.GetById(product.Id)!.CostPrice;

    [Fact]
    public void New_order_is_saved_as_numbered_draft_with_totals_and_round_trips()
    {
        var supplier = NewSupplier();
        var a = NewProduct(suffix: "a");
        var b = NewProduct(suffix: "b");
        var po = Draft(supplier, Line(a, 10, 1_500), Line(b, 3, 2_000));

        Assert.Matches($@"^PO-{DateTime.Now:yyyyMMdd}-\d{{4,}}$", po.Number);
        Assert.Equal("Draft", po.Status);
        Assert.Equal(21_000, po.Total);

        var loaded = _orders.GetById(po.Id)!;
        Assert.Equal(po.Number, loaded.Number);
        Assert.Equal(supplier.Name, loaded.SupplierName);
        Assert.Equal("uji", loaded.Note);
        Assert.Equal(21_000, loaded.Total);
        Assert.Equal(2, loaded.Items.Count);
        Assert.Equal([15_000L, 6_000L], loaded.Items.Select(i => i.LineTotal).ToArray());
        Assert.All(loaded.Items, i => Assert.Equal(0, i.ReceivedQty));
        Assert.All(loaded.Items, i => Assert.Equal("pcs", i.UnitName));
        Assert.Null(_orders.GetById(long.MaxValue));
    }

    [Fact]
    public void Invalid_orders_are_rejected_without_creating_anything()
    {
        var supplier = NewSupplier();
        var product = NewProduct(suffix: "v");
        var before = _orders.GetAll(DateTime.Today, DateTime.Today).Count;

        void Rejects(PurchaseOrder po, string fragment)
            => Assert.Contains(fragment, Assert.Throws<InvalidOperationException>(() => _orders.Save(po)).Message);

        Rejects(new PurchaseOrder { SupplierId = 0, Items = [Line(product, 1, 100)] }, "pemasok");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id }, "minimal satu barang");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id, Items = [Line(product, 0, 100)] }, "lebih dari nol");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id, Items = [Line(product, 1, -1)] }, "negatif");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id, Items = [Line(product, 1, 100), Line(product, 2, 100)] }, "Gabungkan");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id, Status = "Ordered", Items = [Line(product, 1, 100)] }, "draf");
        Rejects(new PurchaseOrder { SupplierId = long.MaxValue, Items = [Line(product, 1, 100)] }, "Pemasok");
        Rejects(new PurchaseOrder { SupplierId = supplier.Id, Items = [new PurchaseOrderItem { ProductId = long.MaxValue, Name = "Hantu", Qty = 1 }] }, "Hantu");

        Assert.Equal(before, _orders.GetAll(DateTime.Today, DateTime.Today).Count);
    }

    [Fact]
    public void Draft_can_be_edited_but_not_after_it_is_ordered()
    {
        var supplier = NewSupplier();
        var a = NewProduct(suffix: "e1");
        var b = NewProduct(suffix: "e2");
        var po = Draft(supplier, Line(a, 5, 1_000));
        var number = po.Number;

        po.Items = [Line(b, 2, 3_000)];
        po.Note = "revisi";
        _orders.Save(po);

        var loaded = _orders.GetById(po.Id)!;
        Assert.Equal(number, loaded.Number);
        Assert.Equal(6_000, loaded.Total);
        Assert.Equal(b.Id, Assert.Single(loaded.Items).ProductId);
        Assert.Equal("revisi", loaded.Note);

        _orders.SetStatus(po.Id, "Ordered");
        po.Items = [Line(a, 1, 1)];
        Assert.Contains("draf", Assert.Throws<InvalidOperationException>(() => _orders.Save(po)).Message);
    }

    [Fact]
    public void Status_changes_only_apply_to_drafts_and_only_to_known_values()
    {
        var supplier = NewSupplier();
        var product = NewProduct(suffix: "s");
        var po = Draft(supplier, Line(product, 1, 100));

        Assert.Throws<InvalidOperationException>(() => _orders.SetStatus(po.Id, "Received"));
        Assert.Throws<InvalidOperationException>(() => _orders.SetStatus(po.Id, "bebas"));

        _orders.SetStatus(po.Id, "Ordered");
        Assert.Equal("Ordered", _orders.GetById(po.Id)!.Status);
        Assert.Throws<InvalidOperationException>(() => _orders.SetStatus(po.Id, "Cancelled")); // not a draft any more

        var other = Draft(supplier, Line(product, 1, 100));
        _orders.SetStatus(other.Id, "Cancelled");
        Assert.Equal("Cancelled", _orders.GetById(other.Id)!.Status);
        Assert.Throws<InvalidOperationException>(() => _orders.SetStatus(long.MaxValue, "Ordered"));
    }

    [Fact]
    public void GetAll_filters_by_status_and_date()
    {
        var supplier = NewSupplier();
        var product = NewProduct(suffix: "g");
        var draft = Draft(supplier, Line(product, 1, 100));
        var ordered = Draft(supplier, Line(product, 1, 100));
        _orders.SetStatus(ordered.Id, "Ordered");

        var today = _orders.GetAll(DateTime.Today, DateTime.Today);
        Assert.Contains(today, o => o.Id == draft.Id);
        Assert.Contains(today, o => o.Id == ordered.Id);

        var onlyOrdered = _orders.GetAll(DateTime.Today, DateTime.Today, "Ordered");
        Assert.Contains(onlyOrdered, o => o.Id == ordered.Id);
        Assert.DoesNotContain(onlyOrdered, o => o.Id == draft.Id);

        Assert.DoesNotContain(_orders.GetAll(DateTime.Today.AddDays(-30), DateTime.Today.AddDays(-2)), o => o.Id == draft.Id);
    }

    [Fact]
    public void Full_receipt_adds_stock_averages_cost_creates_invoice_and_completes_order()
    {
        var supplier = NewSupplier();
        var product = NewProduct(stock: 10, cost: 100, suffix: "r");
        var po = Draft(supplier, Line(product, 10, 200));
        _orders.SetStatus(po.Id, "Ordered");

        _orders.Receive(po.Id);

        Assert.Equal(20, StockOf(product));
        Assert.Equal(150, CostOf(product)); // (10*100 + 10*200) / 20
        var received = _orders.GetById(po.Id)!;
        Assert.Equal("Received", received.Status);
        Assert.NotNull(received.ReceivedAt);
        Assert.Equal(10, Assert.Single(received.Items).ReceivedQty);

        var movement = _products.GetMovements(50, product.Id).First(m => m.Type == "po");
        Assert.Equal(10, movement.QtyDelta);
        Assert.Equal(po.Number, movement.Reference);

        var invoice = new SupplierFinanceRepository().GetInvoices(po.Number).Single();
        Assert.Equal(2_000, invoice.Total);
        Assert.Equal(supplier.Id, invoice.SupplierId);
    }

    [Fact]
    public void Partial_receipts_accumulate_until_the_order_is_complete()
    {
        var supplier = NewSupplier();
        var product = NewProduct(stock: 0, cost: 0, suffix: "p");
        var po = Draft(supplier, Line(product, 10, 300));
        _orders.SetStatus(po.Id, "Ordered");
        var itemId = _orders.GetById(po.Id)!.Items.Single().Id;

        _orders.Receive(po.Id, [new PurchaseReceiptLine(itemId, 4, new DateTime(2027, 1, 31))], "INV-001", DateTime.Today.AddDays(14));
        var half = _orders.GetById(po.Id)!;
        Assert.Equal("PartiallyReceived", half.Status);
        Assert.Null(half.ReceivedAt);
        Assert.Equal(4, half.Items.Single().ReceivedQty);
        Assert.Equal(6, half.Items.Single().RemainingQty);
        Assert.Equal(4, StockOf(product));
        Assert.Equal(300, CostOf(product));

        var firstInvoice = new SupplierFinanceRepository().GetInvoices(po.Number).Single();
        Assert.Equal(1_200, firstInvoice.Total);
        Assert.Equal("INV-001", firstInvoice.SupplierReference);
        Assert.Equal(DateTime.Today.AddDays(14), firstInvoice.DueDate.Date);

        _orders.Receive(po.Id); // the remaining 6
        Assert.Equal("Received", _orders.GetById(po.Id)!.Status);
        Assert.Equal(10, StockOf(product));
        Assert.Equal(2, new SupplierFinanceRepository().GetInvoices(po.Number).Count);
    }

    [Fact]
    public void Invalid_receipts_are_rejected_and_leave_stock_untouched()
    {
        var supplier = NewSupplier();
        var a = NewProduct(stock: 5, cost: 100, suffix: "i1");
        var b = NewProduct(stock: 5, cost: 100, suffix: "i2");
        var po = Draft(supplier, Line(a, 5, 100), Line(b, 5, 100));
        _orders.SetStatus(po.Id, "Ordered");
        var items = _orders.GetById(po.Id)!.Items;

        void Rejects(IReadOnlyList<PurchaseReceiptLine> lines)
            => Assert.Throws<InvalidOperationException>(() => _orders.Receive(po.Id, lines));

        Rejects([new PurchaseReceiptLine(items[0].Id, 0)]);
        Rejects([new PurchaseReceiptLine(items[0].Id, 1), new PurchaseReceiptLine(items[0].Id, 1)]);
        Rejects([new PurchaseReceiptLine(long.MaxValue, 1)]);
        Rejects([]);
        // The first line is valid but the second exceeds the remaining quantity: nothing may be applied.
        Rejects([new PurchaseReceiptLine(items[0].Id, 2), new PurchaseReceiptLine(items[1].Id, 99)]);

        Assert.Equal(5, StockOf(a));
        Assert.Equal(5, StockOf(b));
        Assert.Equal("Ordered", _orders.GetById(po.Id)!.Status);
        Assert.Empty(new SupplierFinanceRepository().GetInvoices(po.Number));
    }

    [Fact]
    public void Completed_or_cancelled_orders_cannot_be_received_again()
    {
        var supplier = NewSupplier();
        var product = NewProduct(suffix: "d");
        var done = Draft(supplier, Line(product, 2, 100));
        _orders.Receive(done.Id); // receiving straight from draft is allowed
        Assert.Equal(2, StockOf(product));
        Assert.Throws<InvalidOperationException>(() => _orders.Receive(done.Id));

        var cancelled = Draft(supplier, Line(product, 2, 100));
        _orders.SetStatus(cancelled.Id, "Cancelled");
        Assert.Throws<InvalidOperationException>(() => _orders.Receive(cancelled.Id));
        Assert.Throws<InvalidOperationException>(() => _orders.Receive(long.MaxValue));
        Assert.Equal(2, StockOf(product));
    }
}
