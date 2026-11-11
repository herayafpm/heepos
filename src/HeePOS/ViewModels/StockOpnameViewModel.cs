using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class StockOpnameViewModel : ObservableObject, IRefreshable
{
    private readonly StockOpnameRepository _opnames;
    private readonly ProductRepository _products;
    private readonly DialogService _dialogs;
    private readonly ReceiptService _receipt;
    private string _filterStatus = "";
    private int _page;
    private bool _hasNext;
    private StockOpname? _selected;
    private string _status = "";

    public StockOpnameViewModel(StockOpnameRepository opnames, ProductRepository products,
        DialogService dialogs, ReceiptService? receipt = null)
    {
        _opnames = opnames;
        _products = products;
        _dialogs = dialogs;
        _receipt = receipt ?? new ReceiptService(new SettingsRepository());
        NewCommand = new RelayCommand(NewOpname);
        RefreshCommand = new RelayCommand(Refresh);
        DetailCommand = new RelayCommand(ShowDetail, () => Selected is not null);
        ResumeCommand = new RelayCommand(Resume, () => Selected is { Status: "Draft" });
        PrintCommand = new RelayCommand(Print, () => Selected is not null);
        SavePdfCommand = new RelayCommand(SavePdf, () => Selected is not null);
        PreviousCommand = new RelayCommand(() => { _page--; LoadPage(); }, () => _page > 0);
        NextCommand = new RelayCommand(() => { _page++; LoadPage(); }, () => _hasNext);
        Refresh();
    }

    public ObservableCollection<StockOpname> Sessions { get; } = new();
    public RelayCommand NewCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand DetailCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand PrintCommand { get; }
    public RelayCommand SavePdfCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public string FilterStatus { get => _filterStatus; set { if (Set(ref _filterStatus, value)) Refresh(); } }

    public StockOpname? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    }
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh()
    {
        _page = 0; LoadPage();
    }

    private void LoadPage()
    {
        Selected = null;
        Sessions.Clear();
        var rows = _opnames.GetAll(101, FilterStatus, _page * 100);
        _hasNext = rows.Count > 100;
        foreach (var session in rows.Take(100)) Sessions.Add(session);
        PreviousCommand.RaiseCanExecuteChanged(); NextCommand.RaiseCanExecuteChanged();
        Status = $"Halaman {_page + 1} · {Sessions.Count:N0} sesi opname.";
    }

    private void NewOpname()
        => OpenDialog(null);

    private void Resume()
    {
        if (Selected is not { Status: "Draft" }) return;
        var draft = _opnames.GetById(Selected.Id);
        if (draft is not { Status: "Draft" }) { Refresh(); return; }
        OpenDialog(draft);
    }

    private void OpenDialog(StockOpname? draft)
    {
        if (draft is null && _products.GetAll(limit: 1).Count == 0)
        {
            _dialogs.Info("Belum ada produk untuk dihitung.", "Stok Opname");
            return;
        }

        var dialog = new StockOpnameDialog(_products, _opnames, _dialogs, draft)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        dialog.ShowDialog();
        if (dialog.Completed || dialog.DraftSaved)
        {
            Refresh();
            Status = dialog.Completed ? "Opname selesai; stok telah disesuaikan." : "Draf tersimpan; stok belum disesuaikan.";
        }
    }

    private void Print()
    {
        if (Selected is null) return;
        try
        {
            var detail = _opnames.GetById(Selected.Id);
            if (detail is not null) _receipt.PrintReport("STOK OPNAME", InventoryDocuments.StockOpname(detail));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Cetak Opname"); }
    }

    private void SavePdf()
    {
        if (Selected is null) return;
        try
        {
            var detail = _opnames.GetById(Selected.Id)
                ?? throw new InvalidOperationException("Opname tidak ditemukan.");
            _dialogs.SaveReportPdf("STOK OPNAME", InventoryDocuments.StockOpname(detail),
                $"SO-{detail.Number}.pdf");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Simpan PDF Opname"); }
    }

    private void ShowDetail()
    {
        if (Selected is null) return;
        if (Selected.Status == "Draft") { Resume(); return; }
        var detail = _opnames.GetById(Selected.Id);
        if (detail is null) return;
        var changed = detail.Items.Count(i => i.Difference != 0);
        _dialogs.Info(
            $"{detail.Number}\n\n" +
            $"Produk dihitung: {detail.ItemCount:N0}\n" +
            $"Produk disesuaikan: {changed:N0}\n" +
            $"Total selisih qty: {detail.TotalDifference:+#,0;-#,0;0}\n" +
            $"Catatan: {detail.Note}",
            "Detail Stok Opname");
    }
}
