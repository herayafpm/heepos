using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SupplierRepositoryTests
{
    private readonly SupplierRepository _suppliers = new();
    private readonly string _tag = "Pem" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public void Save_trims_fields_assigns_id_and_round_trips()
    {
        var supplier = new Supplier { Name = $"  {_tag} A  ", Phone = " 0812 ", Address = " Jl. Mawar ", Note = " tunai " };
        _suppliers.Save(supplier);

        Assert.True(supplier.Id > 0);
        var loaded = _suppliers.GetById(supplier.Id)!;
        Assert.Equal($"{_tag} A", loaded.Name);
        Assert.Equal("0812", loaded.Phone);
        Assert.Equal("Jl. Mawar", loaded.Address);
        Assert.Equal("tunai", loaded.Note);
        Assert.True(loaded.IsActive);
        Assert.Equal($"{_tag} A · 0812", loaded.DisplayName);
        Assert.Null(_suppliers.GetById(long.MaxValue));
    }

    [Fact]
    public void Name_is_required_and_unique_ignoring_case()
    {
        Assert.Throws<InvalidOperationException>(() => _suppliers.Save(new Supplier { Name = "   " }));

        _suppliers.Save(new Supplier { Name = _tag + " Unik" });
        var error = Assert.Throws<InvalidOperationException>(() =>
            _suppliers.Save(new Supplier { Name = (_tag + " UNIK").ToUpperInvariant() }));
        Assert.Contains("sudah ada", error.Message);
    }

    [Fact]
    public void Update_keeps_id_and_allows_the_same_name_for_the_same_supplier()
    {
        var supplier = new Supplier { Name = _tag + " Lama", Phone = "1" };
        _suppliers.Save(supplier);
        var id = supplier.Id;

        supplier.Phone = "2";
        _suppliers.Save(supplier); // same name, same id: not a duplicate
        supplier.Name = _tag + " Baru";
        _suppliers.Save(supplier);

        Assert.Equal(id, supplier.Id);
        var loaded = _suppliers.GetById(id)!;
        Assert.Equal(_tag + " Baru", loaded.Name);
        Assert.Equal("2", loaded.Phone);

        var other = new Supplier { Name = _tag + " Lain" };
        _suppliers.Save(other);
        other.Name = _tag + " baru";
        Assert.Throws<InvalidOperationException>(() => _suppliers.Save(other));
    }

    [Fact]
    public void Inactive_suppliers_are_hidden_from_lists_and_search_until_requested()
    {
        var supplier = new Supplier { Name = _tag + " Nonaktif" };
        _suppliers.Save(supplier);
        _suppliers.SetActive(supplier.Id, false);

        Assert.DoesNotContain(_suppliers.GetAll(), s => s.Id == supplier.Id);
        Assert.Contains(_suppliers.GetAll(includeInactive: true), s => s.Id == supplier.Id);
        Assert.DoesNotContain(_suppliers.Search(_tag), s => s.Id == supplier.Id);

        _suppliers.SetActive(supplier.Id, true);
        Assert.Contains(_suppliers.Search(_tag), s => s.Id == supplier.Id);
        Assert.Throws<InvalidOperationException>(() => _suppliers.SetActive(long.MaxValue, true));
    }

    [Fact]
    public void Search_matches_name_phone_or_address_and_honours_the_limit()
    {
        for (var i = 0; i < 3; i++)
            _suppliers.Save(new Supplier { Name = $"{_tag} Cari {i}", Phone = $"{_tag}-tel{i}", Address = "Gudang Utara" });

        Assert.Equal(3, _suppliers.Search(_tag + " Cari").Count);
        Assert.Equal(3, _suppliers.Search(_tag + "-tel").Count);
        Assert.Equal(2, _suppliers.Search(_tag, limit: 2).Count);
        Assert.Contains(_suppliers.Search("Gudang Utara"), s => s.Name.StartsWith(_tag));
        Assert.Empty(_suppliers.Search(_tag + "-tidak-ada"));
    }

    [Fact]
    public void GetAll_is_sorted_by_name_ignoring_case()
    {
        _suppliers.Save(new Supplier { Name = _tag + " b" });
        _suppliers.Save(new Supplier { Name = _tag + " A" });
        _suppliers.Save(new Supplier { Name = _tag + " c" });
        var names = _suppliers.GetAll().Where(s => s.Name.StartsWith(_tag)).Select(s => s.Name).ToArray();
        Assert.Equal([_tag + " A", _tag + " b", _tag + " c"], names);
    }
}
