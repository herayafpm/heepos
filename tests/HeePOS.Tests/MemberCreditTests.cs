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
        var sale1 = _sales.CreateSale(KasbonSale(p, m, 2));
        Assert.Equal(6_000, sale1.CreditBalanceAfter);
        Assert.Equal(6_000, _sales.GetSale(sale1.Id)!.CreditBalanceAfter); // cetak ulang konsisten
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
    public void Kasbon_requires_member_with_limit_and_requires_member()
    {
        var p = NewProduct(); var noLimit = NewMember(0);
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(KasbonSale(p, noLimit)));

        var m = NewMember(50_000);
        var anon = KasbonSale(p, m); anon.MemberId = null; anon.MemberName = "";
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(anon));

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
    public void Settlement_allows_one_partial_kasbon_line_but_not_more_than_total()
    {
        Assert.Equal(0, PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 5_000 }]));
        Assert.Equal(0, PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 2_000 }, new SalePayment { Method = "Tunai", Amount = 3_000 }]));
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 6_000 }]));
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 2_000 }, new SalePayment { Method = "Kasbon", Amount = 3_000 }]));
        // Kembalian hanya dari tunai, bukan dari kasbon.
        Assert.Throws<InvalidOperationException>(() => PaymentSettlement.CalculateChange(5_000, [new SalePayment { Method = "Kasbon", Amount = 4_000 }, new SalePayment { Method = "QRIS", Amount = 2_000 }]));
    }

    private Sale SplitSale(Product p, Member m, int qty, long kasbon, long cash)
    {
        var s = KasbonSale(p, m, qty);
        s.Payments = [new SalePayment { Method = "Kasbon", Amount = kasbon }, new SalePayment { Method = "Tunai", Amount = cash }];
        return s;
    }

    [Fact]
    public void Split_sale_charges_only_the_kasbon_portion_and_enforces_limit()
    {
        EnsureShift();
        var m = NewMember(5_000); var p = NewProduct();
        _sales.CreateSale(SplitSale(p, m, 2, 4_000, 2_000));
        Assert.Equal(4_000, _credit.GetBalance(m.Id));
        Assert.Throws<InvalidOperationException>(() => _sales.CreateSale(SplitSale(p, m, 2, 3_000, 3_000))); // 7.000 > 5.000
        Assert.Equal(4_000, _credit.GetBalance(m.Id));
    }

    [Fact]
    public void Split_sale_void_and_return_reverse_the_right_amounts()
    {
        EnsureShift();
        var m = NewMember(20_000); var p = NewProduct();
        // total 9.000: kasbon 6.000 + tunai 3.000
        var sale = _sales.CreateSale(SplitSale(p, m, 3, 6_000, 3_000));
        // retur 1 pcs (3.000) -> kembali ke tunai, utang tetap
        var r1 = _sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "r1");
        Assert.Equal(3_000, r1.CashRefund);
        Assert.Equal(6_000, _credit.GetBalance(m.Id));
        // retur 1 pcs lagi -> sepenuhnya mengurangi utang
        var r2 = _sales.CreateReturn(sale.Id, new Dictionary<long, long> { [sale.Items[0].Id] = 1 }, true, "r2");
        Assert.Equal(0, r2.CashRefund);
        Assert.Equal(3_000, _credit.GetBalance(m.Id));

        var other = _sales.CreateSale(SplitSale(p, m, 3, 6_000, 3_000));
        Assert.Equal(9_000, _credit.GetBalance(m.Id));
        _sales.VoidSale(other.Id, "batal");
        Assert.Equal(3_000, _credit.GetBalance(m.Id));
    }

    [Fact]
    public void Dashboard_flags_debtors_without_activity_for_over_30_days()
    {
        var m = NewMember(100_000_000);
        var p = new Product { Barcode = $"KB-{_tag}", Name = $"Mahal {_tag}", Unit = "pcs", CostPrice = 1_000, SellPrice = 50_000_000, Stock = 5 };
        _products.Save(p);
        var sale = KasbonSale(p, m, 1);
        sale.Subtotal = sale.Total = 50_000_000; sale.Payments[0].Amount = 50_000_000;
        sale.Items[0].UnitCost = 1_000; sale.Items[0].UnitPrice = 50_000_000; sale.Items[0].LineTotal = 50_000_000;
        _sales.CreateSale(sale);
        var dash = new DashboardRepository();
        Assert.DoesNotContain(dash.GetSnapshot().Alerts, a => a.Title == "Kasbon lama: " + m.Name);
        var later = dash.GetSnapshot(DateTime.Now.AddDays(40));
        Assert.Contains(later.Alerts, a => a.Title == "Kasbon lama: " + m.Name);
        Assert.True(later.CustomerCredit >= 50_000_000);
    }
}
