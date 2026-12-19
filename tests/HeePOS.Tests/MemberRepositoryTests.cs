using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class MemberRepositoryTests
{
    private readonly MemberRepository _members = new();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private string NewPhone() => "08" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    private Member Create(string? name = null, long points = 0, string? phone = null)
    {
        var m = new Member { Name = name ?? "Member " + _tag, Phone = phone ?? NewPhone(), Points = points, Note = "  catatan  " };
        _members.Save(m);
        return m;
    }

    [Fact]
    public void New_member_gets_sequential_code_and_opening_points_history()
    {
        var m = Create(points: 25);

        Assert.Matches(@"^M\d{6,}$", m.Code);
        Assert.Equal("M" + m.Id.ToString("000000"), m.Code);
        var loaded = _members.GetById(m.Id)!;
        Assert.Equal(25, loaded.Points);
        Assert.Equal("catatan", loaded.Note);
        Assert.True(loaded.IsActive);

        var history = Assert.Single(_members.GetPointHistory(m.Id));
        Assert.Equal(25, history.Earned);
        Assert.Equal(25, history.Balance);
        Assert.Null(_members.GetById(long.MaxValue));
    }

    [Fact]
    public void Validation_rejects_blank_name_short_phone_and_duplicate_phone()
    {
        Assert.Throws<InvalidOperationException>(() => _members.Save(new Member { Name = "  " }));
        Assert.Throws<InvalidOperationException>(() => _members.Save(new Member { Name = "A", Phone = "123" }));

        var first = Create();
        var clash = new Member { Name = "Lain", Phone = first.Phone };
        Assert.Throws<InvalidOperationException>(() => _members.Save(clash));
        Assert.Equal(0, clash.Id);

        // Editing a member while keeping its own phone is fine.
        first.Name = "Diubah " + _tag;
        _members.Save(first);
        Assert.Equal("Diubah " + _tag, _members.GetById(first.Id)!.Name);
    }

    [Fact]
    public void Update_does_not_touch_points_or_code()
    {
        var m = Create(points: 10);
        var code = m.Code;
        m.Points = 9_999; // must be ignored on update
        m.Name = "Nama Baru " + _tag;
        _members.Save(m);

        var loaded = _members.GetById(m.Id)!;
        Assert.Equal(10, loaded.Points);
        Assert.Equal(code, loaded.Code);
        Assert.Single(_members.GetPointHistory(m.Id));
    }

    [Fact]
    public void Lookup_by_code_or_phone_and_search_only_see_active_members()
    {
        var m = Create(name: "Cari " + _tag);

        Assert.Equal(m.Id, _members.GetByCodeOrPhone(m.Code.ToLowerInvariant())!.Id);
        Assert.Equal(m.Id, _members.GetByCodeOrPhone(" " + m.Phone + " ")!.Id);
        Assert.Null(_members.GetByCodeOrPhone(""));
        Assert.Null(_members.GetByCodeOrPhone("tidak-ada-" + _tag));
        Assert.Contains(_members.Search("Cari " + _tag), x => x.Id == m.Id);

        _members.SetActive(m.Id, false);
        Assert.Null(_members.GetByCodeOrPhone(m.Code));
        Assert.DoesNotContain(_members.Search("Cari " + _tag), x => x.Id == m.Id);
        Assert.DoesNotContain(_members.GetAll(), x => x.Id == m.Id);
        Assert.Contains(_members.GetAll(includeInactive: true), x => x.Id == m.Id && !x.IsActive);

        _members.SetActive(m.Id, true);
        Assert.NotNull(_members.GetByCodeOrPhone(m.Code));
        Assert.Throws<InvalidOperationException>(() => _members.SetActive(long.MaxValue, true));
    }

    [Fact]
    public void Transaction_points_accumulate_and_history_is_newest_first()
    {
        var m = Create(points: 5);
        using (var conn = Db.Open())
        using (var tx = conn.BeginTransaction())
        {
            MemberRepository.AddTransactionPoints(conn, tx, m.Id, earned: 10, redeemed: 3, spend: 50_000, "2026-01-01T10:00:00", reference: "S-1");
            MemberRepository.AddTransactionPoints(conn, tx, m.Id, earned: 4, redeemed: 0, spend: 20_000, "2026-01-01T11:00:00", reference: "S-2");
            tx.Commit();
        }

        var loaded = _members.GetById(m.Id)!;
        Assert.Equal(16, loaded.Points);
        Assert.Equal(70_000, loaded.TotalSpend);

        var history = _members.GetPointHistory(m.Id);
        Assert.Equal(3, history.Count);
        Assert.Equal("S-2", history[0].Reference);
        Assert.Equal(16, history[0].Balance);
        Assert.Single(_members.GetPointHistory(m.Id, offset: 0, limit: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _members.GetPointHistory(m.Id, limit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _members.GetPointHistory(m.Id, offset: -1));
    }

    [Fact]
    public void Redemption_validation_blocks_overspend_and_inactive_members_and_spend_never_goes_negative()
    {
        var m = Create(points: 5);
        using (var conn = Db.Open())
        using (var tx = conn.BeginTransaction())
        {
            Assert.Throws<InvalidOperationException>(() =>
                MemberRepository.AddTransactionPoints(conn, tx, m.Id, 0, 6, 0, "2026-01-01T10:00:00", validateRedemption: true));
            Assert.Throws<InvalidOperationException>(() =>
                MemberRepository.AddTransactionPoints(conn, tx, long.MaxValue, 0, 0, 0, "2026-01-01T10:00:00"));
            MemberRepository.AddTransactionPoints(conn, tx, m.Id, 0, 5, -1_000_000, "2026-01-01T10:00:00", validateRedemption: true);
            tx.Commit();
        }
        var loaded = _members.GetById(m.Id)!;
        Assert.Equal(0, loaded.Points);
        Assert.Equal(0, loaded.TotalSpend);

        _members.SetActive(m.Id, false);
        using var conn2 = Db.Open();
        using var tx2 = conn2.BeginTransaction();
        Assert.Throws<InvalidOperationException>(() =>
            MemberRepository.AddTransactionPoints(conn2, tx2, m.Id, 0, 0, 0, "2026-01-01T10:00:00", validateRedemption: true));
    }
}
