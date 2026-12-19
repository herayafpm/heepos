using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class HeldCartRepositoryTests
{
    private readonly HeldCartRepository _carts = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private HeldCart NewCart(string? label = null, params HeldCartLine[] lines)
        => new()
        {
            Label = label ?? "Keranjang " + _tag,
            MemberId = 5, TransactionDiscount = 250, DiscountLabel = "Promo", PointsToRedeem = 3,
            Items = lines.Length > 0 ? [.. lines] : [new HeldCartLine(1, null, 2, 100), new HeldCartLine(2, 7, 1, 0)]
        };

    [Fact]
    public void Saved_cart_round_trips_with_all_fields()
    {
        var cart = NewCart();
        _carts.Save(cart);

        Assert.True(cart.Id > 0);
        Assert.Equal(1, cart.Revision);
        var loaded = _carts.GetAll().Single(c => c.Id == cart.Id);
        Assert.Equal(cart.Label, loaded.Label);
        Assert.Equal(5, loaded.MemberId);
        Assert.Equal(250, loaded.TransactionDiscount);
        Assert.Equal("Promo", loaded.DiscountLabel);
        Assert.Equal(3, loaded.PointsToRedeem);
        Assert.Equal(cart.Items, loaded.Items);
        Assert.Equal(cart.Revision, loaded.Revision);
        Assert.Contains("2 baris", loaded.Summary);
    }

    [Fact]
    public void Invalid_carts_are_rejected()
    {
        void Rejects(HeldCart cart) => Assert.Throws<InvalidOperationException>(() => _carts.Save(cart));
        Rejects(new HeldCart { Label = "Kosong" });
        Rejects(NewCart(lines: new HeldCartLine(1, null, 0, 0)));
        Rejects(NewCart(lines: new HeldCartLine(1, null, 1, -5)));
        Rejects(NewCart(label: "   "));
        Rejects(NewCart(label: new string('x', 151)));
        var negative = NewCart(); negative.TransactionDiscount = -1; Rejects(negative);
        Assert.DoesNotContain(_carts.GetAll(), c => c.Label.Length > 150);
    }

    [Fact]
    public void Update_requires_the_current_revision()
    {
        var cart = NewCart();
        _carts.Save(cart);
        var stale = _carts.GetAll().Single(c => c.Id == cart.Id);

        cart.Label = "Diubah " + _tag;
        _carts.Save(cart);
        Assert.Equal(2, cart.Revision);

        var error = Assert.Throws<InvalidOperationException>(() => _carts.Save(stale));
        Assert.Contains("sudah diubah", error.Message);
        Assert.Equal("Diubah " + _tag, _carts.GetAll().Single(c => c.Id == cart.Id).Label);
    }

    [Fact]
    public void Delete_needs_matching_revision_and_removes_the_cart()
    {
        var cart = NewCart();
        _carts.Save(cart);

        Assert.Throws<InvalidOperationException>(() => _carts.Delete(cart.Id, cart.Revision + 1));
        Assert.Contains(_carts.GetAll(), c => c.Id == cart.Id);

        _carts.Delete(cart.Id, cart.Revision);
        Assert.DoesNotContain(_carts.GetAll(), c => c.Id == cart.Id);
        Assert.Throws<InvalidOperationException>(() => _carts.Delete(cart.Id, cart.Revision));
    }

    [Fact]
    public void GetAll_lists_newest_first_and_clamps_the_limit()
    {
        var first = NewCart("A " + _tag); _carts.Save(first);
        var second = NewCart("B " + _tag); _carts.Save(second);

        var all = _carts.GetAll();
        Assert.True(all.FindIndex(c => c.Id == second.Id) < all.FindIndex(c => c.Id == first.Id));
        Assert.Single(_carts.GetAll(0)); // limit is clamped to at least one row
        Assert.True(_carts.GetAll(100000).Count <= 500);
    }
}
