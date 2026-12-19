using System;
using System.Linq;
using HeePOS.Data;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CashDrawerRepositoryTests
{
    private readonly CashDrawerRepository _drawer = new();

    /// <summary>The database is shared and only one shift may be open, so start from a closed drawer.</summary>
    private void CloseAnyOpenShift()
    {
        var open = _drawer.GetOpenShift();
        if (open != null) _drawer.Close(open.Id, _drawer.GetExpectedCash(open.Id), "persiapan uji");
    }

    [Fact]
    public void Shift_lifecycle_tracks_expected_cash_and_difference()
    {
        CloseAnyOpenShift();
        var shift = _drawer.Open(100_000, "Kasir", "  pagi  ");

        Assert.True(shift.IsOpen);
        Assert.Equal(100_000, shift.OpeningCash);
        Assert.Equal("pagi", shift.Note);
        Assert.Equal(shift.Id, _drawer.GetOpenShift()!.Id);
        Assert.Equal(100_000, _drawer.GetExpectedCash(shift.Id));

        _drawer.AddMovement(shift.Id, "in", 25_000, "Tambah modal");
        _drawer.AddMovement(shift.Id, "out", -10_000, "Beli es");
        Assert.Equal(115_000, _drawer.GetExpectedCash(shift.Id));
        Assert.Equal([25_000L, -10_000L], _drawer.GetMovements(shift.Id).Select(m => m.Amount).ToArray());

        var closed = _drawer.Close(shift.Id, 114_000, "selisih kecil");
        Assert.False(closed.IsOpen);
        Assert.Equal(115_000, closed.ExpectedCash);
        Assert.Equal(114_000, closed.ClosingCash);
        Assert.Equal(-1_000, closed.Difference);
        Assert.NotNull(closed.ClosedAt);
        Assert.Null(_drawer.GetOpenShift());
        Assert.Contains(_drawer.GetShifts(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1)), s => s.Id == shift.Id);
    }

    [Fact]
    public void Only_one_shift_can_be_open_and_invalid_input_is_rejected()
    {
        CloseAnyOpenShift();
        Assert.Throws<InvalidOperationException>(() => _drawer.Open(-1, "x", ""));
        var shift = _drawer.Open(0, "Kasir", "");

        Assert.Throws<InvalidOperationException>(() => _drawer.Open(0, "Kasir", ""));
        Assert.Throws<InvalidOperationException>(() => _drawer.Close(shift.Id, -5, ""));
        Assert.Throws<InvalidOperationException>(() => _drawer.AddMovement(shift.Id, "in", -5, "arah salah"));
        Assert.Throws<InvalidOperationException>(() => _drawer.AddMovement(shift.Id, "out", 5, "arah salah"));
        Assert.Throws<InvalidOperationException>(() => _drawer.AddMovement(shift.Id, "lain", 5, "jenis salah"));
        Assert.Empty(_drawer.GetMovements(shift.Id));

        _drawer.Close(shift.Id, 0, "");
    }

    [Fact]
    public void Closed_or_unknown_shifts_reject_movements_and_second_close()
    {
        CloseAnyOpenShift();
        var shift = _drawer.Open(10_000, "Kasir", "");
        _drawer.Close(shift.Id, 10_000, "");

        Assert.Throws<InvalidOperationException>(() => _drawer.Close(shift.Id, 10_000, ""));
        Assert.Throws<InvalidOperationException>(() => _drawer.AddMovement(shift.Id, "in", 1_000, "terlambat"));
        Assert.Throws<InvalidOperationException>(() => _drawer.AddMovement(long.MaxValue, "in", 1_000, "tak ada"));
        Assert.Null(_drawer.GetShift(long.MaxValue));
    }

    [Fact]
    public void Report_matches_shift_state()
    {
        CloseAnyOpenShift();
        var shift = _drawer.Open(50_000, "Kasir", "");
        _drawer.AddMovement(shift.Id, "in", 5_000, "setor");

        // Open shift: only the interim (non-final) report is available.
        Assert.Throws<InvalidOperationException>(() => _drawer.GetReport(shift.Id, final: true));
        var interim = _drawer.GetReport(shift.Id, final: false);
        Assert.Equal(55_000, interim.ExpectedCash);

        _drawer.Close(shift.Id, 55_000, "");
        Assert.Throws<InvalidOperationException>(() => _drawer.GetReport(shift.Id, final: false));
        var z = _drawer.GetReport(shift.Id, final: true);
        Assert.Equal(55_000, z.ExpectedCash);
        Assert.Throws<InvalidOperationException>(() => _drawer.GetReport(long.MaxValue, final: true));
    }
}
