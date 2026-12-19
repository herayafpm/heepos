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
            Owner = System.Windows.Application.Current.MainWindow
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
            Owner = System.Windows.Application.Current.MainWindow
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
        if (!_dialogs.RequireOwner()) return;
        if (CurrentShift is null) return;
        var title = type == "in" ? "Kas Masuk" : "Kas Keluar";
        var dialog = new CashAmountDialog(title, title, "Simpan", 0)
        {
            Owner = System.Windows.Application.Current.MainWindow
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
