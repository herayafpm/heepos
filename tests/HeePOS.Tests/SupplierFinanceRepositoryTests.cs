using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SupplierFinanceRepositoryTests
{
    private readonly SupplierFinanceRepository _finance = new();
    private readonly PurchaseOrderRepository _orders = new();
    private readonly ProductRepository _products = new();
    private readonly SupplierRepository _suppliers = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];

    private Supplier NewSupplier()
    {
        var s = new Supplier { Name = "Fin " + _tag + Guid.NewGuid().ToString("N")[..4] };
        _suppliers.Save(s);
        return s;
    }

    private SupplierInvoice Opening(Supplier s, long amount, int dueInDays = 14)
    {
        _finance.AddOpeningInvoice(s.Id, "REF-" + Guid.NewGuid().ToString("N")[..6], DateTime.Today, DateTime.Today.AddDays(dueInDays), amount, "Saldo awal");
        return _finance.GetInvoices(s.Name).Single();
    }

    /// <summary>Receives 10 units @ 1.000 from a fresh PO and returns the resulting invoice (total 10.000).</summary>
    private (SupplierInvoice Invoice, Product Product) ReceivedInvoice()
    {
        var s = NewSupplier();
        var p = new Product { Barcode = $"FIN-{_tag}-{Guid.NewGuid().ToString("N")[..6]}", Name = "Barang fin", Unit = "pcs", CostPrice = 1_000, SellPrice = 1_500 };
        _products.Save(p);
        var po = new PurchaseOrder
        {
            SupplierId = s.Id, OrderDate = DateTime.Now,
            Items = [new PurchaseOrderItem { ProductId = p.Id, Barcode = p.Barcode, Name = p.Name, Qty = 10, UnitCost = 1_000 }]
        };
        _orders.Save(po);
        _orders.Receive(po.Id);
        return (_finance.GetInvoices(s.Name).Single(), p);
    }

    private static void EnsureOpenShift()
    {
        var drawer = new CashDrawerRepository();
        if (drawer.GetOpenShift() == null) drawer.Open(1_000_000, "Uji", "uji pemasok");
    }

    [Fact]
    public void Opening_invoice_creates_numbered_unpaid_bill()
    {
        var s = NewSupplier();
        var inv = Opening(s, 250_000);

        Assert.Matches($@"^BILL-{DateTime.Now:yyyyMMdd}-\d{{4,}}$", inv.Number);
        Assert.Equal(250_000, inv.Total);
        Assert.Equal(250_000, inv.Balance);
        Assert.Equal(s.Name, inv.SupplierName);
        Assert.Equal(inv.Id, _finance.GetInvoice(inv.Id).Id);
        Assert.Throws<InvalidOperationException>(() => _finance.GetInvoice(long.MaxValue));
    }

    [Fact]
    public void Invalid_opening_invoices_are_rejected()
    {
        var s = NewSupplier();
        Assert.Throws<InvalidOperationException>(() => _finance.AddOpeningInvoice(s.Id, "R", DateTime.Today, DateTime.Today, 0, "x"));
        Assert.Throws<InvalidOperationException>(() => _finance.AddOpeningInvoice(s.Id, "", DateTime.Today, DateTime.Today, 100, "x"));
        Assert.Throws<InvalidOperationException>(() => _finance.AddOpeningInvoice(s.Id, "R", DateTime.Today, DateTime.Today, 100, " "));
        Assert.Throws<InvalidOperationException>(() => _finance.AddOpeningInvoice(s.Id, "R", DateTime.Today, DateTime.Today.AddDays(-1), 100, "x"));
        Assert.Throws<InvalidOperationException>(() => _finance.AddOpeningInvoice(long.MaxValue, "R", DateTime.Today, DateTime.Today, 100, "x"));
        Assert.Empty(_finance.GetInvoices(s.Name));
    }

    [Fact]
    public void Transfer_payments_reduce_balance_and_cannot_exceed_it()
    {
        var inv = Opening(NewSupplier(), 100_000);

        _finance.Pay(inv.Id, 40_000, "Transfer", "TRX-1");
        Assert.Equal(60_000, _finance.GetInvoice(inv.Id).Balance);
        Assert.Equal(40_000, _finance.GetInvoice(inv.Id).Paid);

        Assert.Throws<InvalidOperationException>(() => _finance.Pay(inv.Id, 60_001, "Transfer", "TRX-2"));
        Assert.Throws<InvalidOperationException>(() => _finance.Pay(inv.Id, 0, "Transfer", "TRX-2"));
        Assert.Throws<InvalidOperationException>(() => _finance.Pay(inv.Id, 1_000, "Transfer", ""));
        Assert.Throws<InvalidOperationException>(() => _finance.Pay(inv.Id, 1_000, "Kartu", "x"));
        Assert.Equal(60_000, _finance.GetInvoice(inv.Id).Balance);

        _finance.Pay(inv.Id, 60_000, "Transfer", "TRX-3");
        var paid = _finance.GetInvoice(inv.Id);
        Assert.Equal(0, paid.Balance);
        Assert.DoesNotContain(_finance.GetInvoices(paid.SupplierName, unpaidOnly: true), i => i.Id == inv.Id);
        Assert.Contains(_finance.GetInvoices(paid.SupplierName), i => i.Id == inv.Id);
    }

    [Fact]
    public void Cash_payment_is_recorded_in_the_open_shift()
    {
        EnsureOpenShift();
        var drawer = new CashDrawerRepository();
        var shift = drawer.GetOpenShift()!;
        var before = drawer.GetExpectedCash(shift.Id);
        var inv = Opening(NewSupplier(), 50_000);

        _finance.Pay(inv.Id, 20_000, "Tunai", "");

        Assert.Equal(before - 20_000, drawer.GetExpectedCash(shift.Id));
        Assert.Contains(drawer.GetMovements(shift.Id), m => m.Amount == -20_000 && m.Note.Contains(inv.Number));
    }

    [Fact]
    public void Return_credits_the_debt_removes_stock_and_pending_refund_can_be_received()
    {
        var (inv, product) = ReceivedInvoice();
        Assert.Equal(10_000, inv.Total);
        Assert.Equal(10, _products.GetById(product.Id)!.Stock);

        var line = _finance.GetReturnLines(inv.Id).Single();
        Assert.Equal(10, line.ReturnableQty);

        // Return 4 pcs while the invoice is unpaid: debt falls, no refund due.
        _finance.Return(inv.Id, [new SupplierReturnRequest(line.ReceiptItemId, 4)], "Belum diterima", "Rusak");
        var afterReturn = _finance.GetInvoice(inv.Id);
        Assert.Equal(4_000, afterReturn.Returned);
        Assert.Equal(6_000, afterReturn.Balance);
        Assert.Equal(6, _products.GetById(product.Id)!.Stock);
        Assert.Equal(6, _finance.GetReturnLines(inv.Id).Single().ReturnableQty);

        // Over-return is rejected.
        Assert.Throws<InvalidOperationException>(() => _finance.Return(inv.Id,
            [new SupplierReturnRequest(line.ReceiptItemId, 7)], "Belum diterima", "Lagi"));
        // Missing reason / bad method / duplicate lines rejected.
        Assert.Throws<InvalidOperationException>(() => _finance.Return(inv.Id,
            [new SupplierReturnRequest(line.ReceiptItemId, 1)], "Belum diterima", " "));
        Assert.Throws<InvalidOperationException>(() => _finance.Return(inv.Id,
            [new SupplierReturnRequest(line.ReceiptItemId, 1)], "Kartu", "x"));
        Assert.Equal(6, _products.GetById(product.Id)!.Stock);

        // Pay everything that remains, then return 2 more: credit exceeds balance → refund pending.
        _finance.Pay(inv.Id, 6_000, "Transfer", "LUNAS");
        _finance.Return(inv.Id, [new SupplierReturnRequest(line.ReceiptItemId, 2)], "Belum diterima", "Salah kirim");
        var pending = _finance.GetInvoice(inv.Id);
        Assert.Equal(2_000, pending.PendingRefund);
        Assert.Equal(0, pending.Balance);

        Assert.Throws<InvalidOperationException>(() => _finance.ReceiveRefund(inv.Id, 2_001, "Transfer", "RF"));
        Assert.Throws<InvalidOperationException>(() => _finance.ReceiveRefund(inv.Id, 1_000, "Transfer", ""));
        _finance.ReceiveRefund(inv.Id, 2_000, "Transfer", "RF-1");
        var settled = _finance.GetInvoice(inv.Id);
        Assert.Equal(0, settled.PendingRefund);
        Assert.Equal(0, settled.Balance);
        Assert.Equal(4, _products.GetById(product.Id)!.Stock);

        var statement = _finance.GetStatement(inv.Id);
        Assert.Contains(inv.Number, statement);
        Assert.Contains("BARANG RETUR", statement);
        Assert.Contains("Salah kirim", statement);
        Assert.Contains("LUNAS", statement);
    }

    [Fact]
    public void Return_with_expected_balance_detects_a_stale_dialog()
    {
        var (inv, product) = ReceivedInvoice();
        var line = _finance.GetReturnLines(inv.Id).Single();

        Assert.Throws<InvalidOperationException>(() => _finance.Return(inv.Id,
            [new SupplierReturnRequest(line.ReceiptItemId, 1)], "Belum diterima", "Basi", expectedBalance: 9_999));
        Assert.Throws<InvalidOperationException>(() => _finance.Return(inv.Id,
            [new SupplierReturnRequest(line.ReceiptItemId, 1, 3)], "Belum diterima", "Basi"));
        Assert.Equal(10, _products.GetById(product.Id)!.Stock);

        _finance.Return(inv.Id, [new SupplierReturnRequest(line.ReceiptItemId, 1, 0)],
            "Belum diterima", "Segar", expectedBalance: 10_000);
        Assert.Equal(9, _products.GetById(product.Id)!.Stock);
    }

    [Fact]
    public void Debt_summary_lists_open_invoices_only()
    {
        var open = Opening(NewSupplier(), 12_345, dueInDays: 0);
        var paid = Opening(NewSupplier(), 500);
        _finance.Pay(paid.Id, 500, "Transfer", "OK");

        var summary = _finance.GetDebtSummary();
        Assert.Contains(open.Number, summary);
        Assert.DoesNotContain(paid.Number, summary);
        Assert.Contains("Total utang", summary);
    }
}
