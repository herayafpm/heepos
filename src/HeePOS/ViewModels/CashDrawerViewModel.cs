using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class CashDrawerViewModel : ObservableObject, IRefreshable
{
    private readonly CashDrawerRepository _cash;
    private readonly CashCountService _counts = new();
    private readonly DialogService _dialogs;
    private CashShift? _currentShift;
    private CashShift? _selectedShift;
    private long _expectedCash;
    private string _status = "";

    public CashDrawerViewModel(CashDrawerRepository cash, DialogService dialogs)
    {
        _cash = cash;
        _dialogs = dialogs;

        OpenShiftCommand = new RelayCommand(OpenShift);
        CloseShiftCommand = new RelayCommand(CloseShift, () => CurrentShift is not null);
        CashInCommand = new RelayCommand(() => AddMovement("in"), () => CurrentShift is not null);
        CashOutCommand = new RelayCommand(() => AddMovement("out"), () => CurrentShift is not null);
        PrintXCommand = new RelayCommand(() => PrintShift(false), () => CurrentShift is not null);
        PrintZCommand = new RelayCommand(() => PrintShift(true), () => SelectedShift is { IsOpen: false });
        SavePdfXCommand = new RelayCommand(() => SaveShiftPdf(false), () => CurrentShift is not null);
        SavePdfZCommand = new RelayCommand(() => SaveShiftPdf(true), () => SelectedShift is { IsOpen: false });
        RefreshCommand = new RelayCommand(Refresh);
        OpenDrawerCommand = new RelayCommand(OpenDrawer, () => CurrentShift is not null && _dialogs.DrawerEnabled);
        BlindCloseCommand = new RelayCommand(BlindClose, () => CurrentShift is not null);
        HandoverCommand = new RelayCommand(Handover, () => CurrentShift is not null);
        OperatorReportCommand = new RelayCommand(ShowOperatorReport);

        Refresh();
    }

    public ObservableCollection<CashMovement> Movements { get; } = new();
    public ObservableCollection<CashShift> History { get; } = new();

    public RelayCommand PrintXCommand { get; }
    public RelayCommand PrintZCommand { get; }
    public RelayCommand SavePdfXCommand { get; }
    public RelayCommand SavePdfZCommand { get; }
    public CashShift? SelectedShift
    {
        get => _selectedShift;
        set { if (Set(ref _selectedShift, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    }

    private void PrintShift(bool final)
    {
        var shift = final ? SelectedShift : CurrentShift;
        if (shift is null) return;
        try
        {
            var report = _cash.GetReport(shift.Id, final);
            _dialogs.PrintReport(final ? "LAPORAN Z" : "LAPORAN X", InventoryDocuments.CashShift(report));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Laporan Shift"); }
    }

    private void SaveShiftPdf(bool final)
    {
        var shift = final ? SelectedShift : CurrentShift;
        if (shift is null) return;
        try
        {
            var report = _cash.GetReport(shift.Id, final);
            _dialogs.SaveReportPdf(final ? "LAPORAN Z" : "LAPORAN X",
                InventoryDocuments.CashShift(report),
                $"{(final ? "Z" : "X")}-{shift.OpenedAt:yyyyMMdd-HHmmss}.pdf");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Laporan Shift"); }
    }

    public RelayCommand OpenShiftCommand { get; }
    public RelayCommand CloseShiftCommand { get; }
    public RelayCommand CashInCommand { get; }
    public RelayCommand CashOutCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenDrawerCommand { get; }
    public RelayCommand BlindCloseCommand { get; }
    public RelayCommand HandoverCommand { get; }
    public RelayCommand OperatorReportCommand { get; }

    private void BlindClose()
    {
        if (CurrentShift is null) return;
        var dialog = new CashCountDialog("Tutup Kas (Hitung Buta)",
            "Hitung seluruh uang fisik di drawer per pecahan. Kas seharusnya baru dihitung sistem setelah Anda menyimpan; selisih tetap dicatat.",
            blind: true, _counts.GetDenominations()) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var closed = _counts.CloseBlind(CurrentShift.Id, dialog.Counts, dialog.Note);
            Refresh();
            _dialogs.Info($"Kas ditutup (hitung buta).\n\nKas fisik: {Money.Format(closed.ClosingCash ?? 0)}\n" +
                $"Kas seharusnya: {Money.Format(closed.ExpectedCash ?? 0)}\nSelisih: {Money.Format(closed.Difference ?? 0)}", "Tutup Kas");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Tutup Kas"); }
    }

    private void Handover()
    {
        if (CurrentShift is null) return;
        var dialog = new CashCountDialog("Serah Terima Shift",
            "Hitung uang fisik di drawer. Shift lama ditutup, lalu shift baru dibuka untuk operator penerima dengan kas awal sebesar hasil hitungan.",
            blind: true, _counts.GetDenominations(), askRecipient: true, recipientLabel: "Nama operator penerima") { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() != true) return;
        if (dialog.Recipient.Length == 0) { _dialogs.Error("Nama operator penerima wajib diisi.", "Serah Terima Shift"); return; }
        try
        {
            var next = _counts.Handover(CurrentShift.Id, dialog.Recipient, dialog.Counts, dialog.Note);
            Refresh();
            _dialogs.Info($"Serah terima selesai. Shift baru #{next.Id} dibuka untuk {next.OpenedBy} dengan kas awal {Money.Format(next.OpeningCash)}.", "Serah Terima Shift");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Serah Terima Shift"); }
    }

    private void ShowOperatorReport()
    {
        try
        {
            var to = DateTime.Today;
            var from = to.AddDays(-30);
            var rows = _counts.GetOperatorDiscrepancies(from, to);
            var lines = new List<string>
            {
                $"Periode {from:dd/MM/yyyy} s/d {to:dd/MM/yyyy}", ""
            };
            if (rows.Count == 0) lines.Add("Belum ada shift tertutup pada periode ini.");
            foreach (var row in rows)
            {
                lines.Add($"{row.OperatorName}");
                lines.Add($"  Shift: {row.Shifts} | Selisih total: {Money.Format(row.TotalDifference)}");
                lines.Add($"  Kurang: {row.ShortShifts} shift | Lebih: {row.OverShifts} shift");
                lines.Add($"  Penjualan: {Money.Format(row.TotalSales)} | Tunai: {Money.Format(row.CashSales)}");
                lines.Add("");
            }
            new TextReportWindow("Selisih Kas per Operator", string.Join("\n", lines),
                () => _dialogs.PrintReport("Selisih Kas per Operator", string.Join("\n", lines))) { Owner = AppWindows.Owner }.ShowDialog();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Selisih Kas"); }
    }

    private void OpenDrawer()
    {
        var who = OperatorSession.Current?.Name ?? "Pemilik lokal";
        var error = _dialogs.OpenDrawerManual($"Laci dibuka manual oleh {who} tanpa transaksi");
        if (error is null) Status = "Laci kas dibuka (dicatat di audit).";
        else _dialogs.Error(error, "Laci Kas");
    }

    public CashShift? CurrentShift
    {
        get => _currentShift;
        private set
        {
            if (!Set(ref _currentShift, value)) return;
            OnPropertyChanged(nameof(HasOpenShift));
            OnPropertyChanged(nameof(ShiftStatusLabel));
            OnPropertyChanged(nameof(OpenedLabel));
            OnPropertyChanged(nameof(OpeningCashLabel));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasOpenShift => CurrentShift is not null;
    public string ShiftStatusLabel => CurrentShift is null ? "Kas belum dibuka" : $"Kas dibuka · {CurrentShift.OpenedBy}";
    public string OpenedLabel => CurrentShift is null ? "-" : CurrentShift.OpenedAt.ToString("dd/MM/yyyy HH:mm");
    public string OpeningCashLabel => CurrentShift is null ? "-" : Money.Format(CurrentShift.OpeningCash);
    public long ExpectedCash { get => _expectedCash; private set { if (Set(ref _expectedCash, value)) OnPropertyChanged(nameof(ExpectedCashLabel)); } }
    public string ExpectedCashLabel => Money.Format(ExpectedCash);
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh()
    {
        CurrentShift = _cash.GetOpenShift();
        ExpectedCash = CurrentShift is null ? 0 : _cash.GetExpectedCash(CurrentShift.Id);

        Movements.Clear();
        if (CurrentShift is not null)
            foreach (var movement in _cash.GetMovements(CurrentShift.Id)) Movements.Add(movement);

        SelectedShift = null;
        History.Clear();
        foreach (var shift in _cash.GetShifts(DateTime.Today.AddDays(-30), DateTime.Today)) History.Add(shift);

        if (CurrentShift is null)
            Status = "Buka kas sebelum mulai menerima pembayaran tunai.";
        else
            Status = $"Kas berjalan. Kas seharusnya: {Money.Format(ExpectedCash)}.";
    }

    private void OpenShift()
    {
        var dialog = new CashAmountDialog("Buka Kas", "Kas awal di drawer", "Buka Kas", 0)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            _cash.Open(dialog.Amount, "Pemilik", dialog.Note);
            Refresh();
            _dialogs.Info("Kas berhasil dibuka.", "Kas");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Buka Kas"); }
    }

    private void CloseShift()
    {
        if (CurrentShift is null) return;
        var dialog = new CashAmountDialog("Tutup Kas",
            "Hitung uang fisik di drawer. Kas seharusnya " + Money.Format(ExpectedCash),
            "Tutup Kas", ExpectedCash)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var closed = _cash.Close(CurrentShift.Id, dialog.Amount, dialog.Note);
            Refresh();
            _dialogs.Info(
                $"Kas ditutup.\n\nKas seharusnya: {Money.Format(closed.ExpectedCash ?? 0)}\n" +
                $"Kas fisik: {Money.Format(closed.ClosingCash ?? 0)}\n" +
                $"Selisih: {Money.Format(closed.Difference ?? 0)}",
                "Tutup Kas");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Tutup Kas"); }
    }

    private void AddMovement(string type)
    {
        if (!_dialogs.RequireManager()) return;
        if (CurrentShift is null) return;
        var title = type == "in" ? "Kas Masuk" : "Kas Keluar";
        var dialog = new CashAmountDialog(title, title, "Simpan", 0)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;
        if (dialog.Amount <= 0)
        {
            _dialogs.Error("Jumlah harus lebih dari nol.", title);
            return;
        }

        try
        {
            _cash.AddMovement(CurrentShift.Id, type,
                type == "in" ? dialog.Amount : -dialog.Amount, dialog.Note);
            Refresh();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, title); }
    }
}
