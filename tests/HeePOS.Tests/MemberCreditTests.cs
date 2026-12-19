using System;
using System.Collections.Generic;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class MemberCreditTests
{
    private readonly MemberRepository _members = new();
    private readonly ProductRepository _products = new();
    private readonly MemberCreditRepository _credit = new();
    private readonly SaleRepository _sales = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private Member NewMember(long limit)
    {
        var phone = "08" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        _members.Save(new Member { Name = $"Kasbon {_tag}", Phone = phone });
        var saved = _members.GetByCodeOrPhone(phone)!;
        if (limit > 0) _credit.SetCreditLimit(saved.Id, limit);
        return _members.GetById(saved.Id)!;
    }

    private Product NewProduct(long stock = 20)
    {
        var p = new Product { Barcode = $"KB-{_tag}", Name = $"Barang {_tag}", Unit = "pcs", CostPrice = 2_000, SellPrice = 3_000, Stock = stock };
        _products.Save(p);
        return p;
    }

    private Sale KasbonSale(Product p, Member m, int qty = 1)
    {
        var total = 3_000L * qty;
        return new Sale
        {
            Subtotal = total, Total = total, MemberId = m.Id, MemberName = m.Name,
            Payments = [new SalePayment { Method = "Kasbon", Amount = total, Detail = "Kasbon" }],
            Items = [new SaleItem { ProductId = p.Id, Barcode = p.Barcode, Name = p.Name, Qty = qty, UnitPrice = 3_000, UnitCost = 2_000, LineTotal = total }]
        };
    }

    private void EnsureShift()
    {
        var drawer = new CashDrawerRepository();
        if (drawer.GetOpenShift() is null) drawer.Open(100_000, "Tes", "");
    }

    [Fact]
    public void New_member_has_no_limit_and_zero_balance()
    {
        var m = NewMember(0);
        Assert.Equal(0, m.CreditLimit);
        Assert.Equal(0, m.CreditBalance);
        Assert.Equal(0, m.CreditAvailable);
    }

    [Fact]
    public void Kasbon_sale_adds_debt_and_respects_the_limit()
    {
        var m = NewMember(10_000); var p = NewProduct();
        _sales.CreateSale(KasbonSale(p, m, 2));
        var after = _members.GetById(m.Id)!;
        Assert.Equal(6_000, after.CreditBalance);
        Assert.Equal(4_000, after.CreditAvailable);

        var ex = Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(KasbonSale(p, m, 2)));
        Assert.Contains("batas kasbon", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(6_000, _credit.GetBalance(m.Id)); // rolled back
        _sales.CreateSale(KasbonSale(p, m, 1)); // 9.000 <= 10.000
        Assert.Equal(9_000, _credit.GetBalance(m.Id));
    }

    [Fact]
    public void Kasbon_requires_member_with_limit_and_cannot_be_mixed()
    {
        var p = NewProduct(); var noLimit = NewMember(0);
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(KasbonSale(p, noLimit)));

        var m = NewMember(50_000);
        var anon = KasbonSale(p, m); anon.MemberId = null; anon.MemberName = "";
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(anon));

        var mixed = KasbonSale(p, m, 2);
        mixed.Payments = [new SalePayment { Method = "Kasbon", Amount = 3_000 }, new SalePayment { Method = "QRIS", Amount = 3_000 }];
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(mixed));
        Assert.Equal(0, _credit.GetBalance(m.Id));
    }

    [Fact]
    public void Transfer_payment_reduces_debt_and_cannot_exceed_it()
    {
        var m = NewMember(20_000); var p = NewProduct();
        _sales.CreateSale(KasbonSale(p, m, 3));
        _credit.ReceivePayment(m.Id, 4_000, "Transfer", "REF-1", "cicilan");
        Assert.Equal(5_000, _credit.GetBalance(m.Id));
        Assert.Throws<InvalidOperationException>(() => _credit.ReceivePayment(m.Id, 9_000, "Transfer", "REF-2", ""));
        Assert.Throws<InvalidOperationException>(() => _credit.ReceivePayment(m.Id, 1_000, "Transfer", "", ""));
        Assert.Throws<InvalidOperationException>(() => _credit.ReceivePayment(m.Id, 1_000, "QRIS", "x", ""));
        var entries = _credit.GetEntries(m.Id);
        Assert.Equal(["Pembayaran", "Kasbon"], entries.Select(e => e.Kind).ToArray());
    }

    [Fact]
    public void Cash_payment_goes_into_the_open_shift_drawer()
    {
        EnsureShift();
        var m = NewMember(20_000); var p = NewProduct();
        _sales.CreateSale(KasbonSale(p, m, 2));
        var drawer = new CashDrawerRepository();
        var shift = drawer.GetOpenShift()!;
        var before = drawer.GetMovements(shift.Id).Count(x => x.Type == "credit-payment");
        _credit.ReceivePayment(m.Id, 6_000, "Tunai", "", "");
        Assert.Equal(0, _credit.GetBalance(m.Id));
        Assert.Equal(before + 1, drawer.GetMovements(shift.Id).Count(x => x.Type == "credit-payment"));
    }

    [Fact]
    public void Voiding_a_kasbon_sale_clears_its_debt()
    {
        var m = NewMember(20_000); var p = NewProduct();
        var sale = _sales.CreateSale(KasbonSale(p, m, 2));
        _sales.VoidSale(sale.Id, "salah catat");
        Assert.Equal(0, _credit.GetBalance(m.Id));
        Assert.Contains(_credit.GetEntries(m.Id), e => e.Kind == "Pembatalan" && e.Amount == -6_000);
    }

    [Fact]
    public void Returning_goods_from_a_kasbon_sale_lowers_debt_not_cash()
    {
        var m = NewMember(20_000); var p = NewProduct();
        var sale = _sales.CreateSale(KasbonSale(p, m, 2));
        var ret = _sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "retur");
        Assert.Equal(0, ret.CashRefund);
        Assert.Equal(3_000, _credit.GetBalance(m.Id));
        Assert.Contains(_credit.GetEntries(m.Id), e => e.Kind == "Retur" && e.Amount == -3_000);
    }

    [Fact]
    public void Owner_adjustment_and_debtor_list_reflect_balances()
    {
        var m = NewMember(20_000); var p = NewProduct();
        _sales.CreateSale(KasbonSale(p, m, 2));
        _credit.Adjust(m.Id, -1_000, "diskon pelunasan");
        Assert.Equal(5_000, _credit.GetBalance(m.Id));
        Assert.Throws<InvalidOperationException>(() => _credit.Adjust(m.Id, 100, ""));
        Assert.Contains(_credit.GetDebtors(), d => d.MemberId == m.Id && d.Balance == 5_000);

        var report = new OperationalReportRepository().Load(OperationalReportKind.Credit, DateTime.Today, DateTime.Today);
        Assert.Equal("LAPORAN PIUTANG KASBON", report.Title);
        Assert.Contains(m.Name, report.Body);
    }

    [Fact]
    public void Limit_must_not_be_negative_and_zero_closes_kasbon()
    {
        var m = NewMember(5_000); var p = NewProduct();
        Assert.Throws<InvalidOperationException>(() => _credit.SetCreditLimit(m.Id, -1));
        _credit.SetCreditLimit(m.Id, 0);
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(KasbonSale(p, m)));
    }

    [Fact]
    public void Settlement_accepts_only_a_full_single_kasbon_payment()
    {
        Assert.Equal(0, PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 5_000 }]));
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 6_000 }]));
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 2_000 }, new SalePayment { Method = "Tunai", Amount = 3_000 }]));
    }
}
