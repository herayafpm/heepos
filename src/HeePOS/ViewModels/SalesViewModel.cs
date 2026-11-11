using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class SalesViewModel : ObservableObject, IRefreshable
{
    private readonly SaleRepository _sales;
    private readonly ReceiptService _receipt;
    private readonly DialogService _dialogs;

    private DateTime _fromDate = DateTime.Today;
    private DateTime _toDate = DateTime.Today;
    private string _query = "";
    private Sale? _selectedSale;
    private string _status = "";
    private const int PageSize = 100;
    private readonly List<long?> _cursors = [null];
    private int _pageIndex;
    private bool _hasNext;
    private DateTime _appliedFrom, _appliedTo;
    private string _appliedQuery = "";

    public SalesViewModel(SaleRepository sales, ReceiptService receipt, DialogService dialogs)
    {
        _sales = sales;
        _receipt = receipt;
        _dialogs = dialogs;

        RefreshCommand = new RelayCommand(Refresh);
        PreviousPageCommand = new RelayCommand(() => { _pageIndex--; LoadPage(); }, () => _pageIndex > 0);
        NextPageCommand = new RelayCommand(() =>
        {
            _cursors.Add(Sales.Last().Id);
            _pageIndex++;
            LoadPage();
        }, () => _hasNext);
        PrintCommand = new RelayCommand(Print, () => SelectedSale is not null);
        SavePdfCommand = new RelayCommand(SavePdf, () => SelectedSale is not null);
        VoidCommand = new RelayCommand(Void, () => SelectedSale is { Status: "Completed" });
        ReturnCommand = new RelayCommand(Return, () => SelectedSale is { Status: "Completed" });
        TodayCommand = new RelayCommand(() => { FromDate = DateTime.Today; ToDate = DateTime.Today; Refresh(); });

        Refresh();
    }

    public ObservableCollection<Sale> Sales { get; } = new();
    public ObservableCollection<SaleItem> SelectedItems { get; } = new();

    public RelayCommand RefreshCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public string PageLabel => $"Halaman {_pageIndex + 1}";
    public RelayCommand PrintCommand { get; }
    public RelayCommand SavePdfCommand { get; }
    public RelayCommand VoidCommand { get; }
    public RelayCommand ReturnCommand { get; }
    public RelayCommand TodayCommand { get; }

    public DateTime FromDate
    {
        get => _fromDate;
        set => Set(ref _fromDate, value);
    }

    public DateTime ToDate
    {
        get => _toDate;
        set => Set(ref _toDate, value);
    }

    public string Query
    {
        get => _query;
        set => Set(ref _query, value);
    }

    public Sale? SelectedSale
    {
        get => _selectedSale;
        set
        {
            if (!Set(ref _selectedSale, value)) return;
            LoadDetails();
            OnPropertyChanged(nameof(CanVoid));
            OnPropertyChanged(nameof(CanReturn));
        }
    }

    public bool CanVoid => SelectedSale is { Status: "Completed" } && SelectedSale.Items.All(i => i.ReturnedQty == 0);
    public bool CanReturn => SelectedSale is { Status: "Completed" } && SelectedSale.Items.Any(i => i.ReturnableQty > 0);
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh()
    {
        _appliedFrom = FromDate.Date;
        _appliedTo = ToDate.Date;
        _appliedQuery = Query;
        _cursors.Clear(); _cursors.Add(null); _pageIndex = 0;
        LoadPage();
    }

    private void LoadPage()
    {
        var selectedId = SelectedSale?.Id ?? 0;
        var list = _sales.GetSales(_appliedFrom, _appliedTo, _appliedQuery, PageSize + 1, _cursors[_pageIndex]);
        _hasNext = list.Count > PageSize;
        if (_hasNext) list.RemoveAt(PageSize);
        if (_cursors.Count > _pageIndex + 1) _cursors.RemoveRange(_pageIndex + 1, _cursors.Count - _pageIndex - 1);
        Sales.Clear();
        foreach (var sale in list) Sales.Add(sale);
        SelectedSale = selectedId > 0 ? Sales.FirstOrDefault(s => s.Id == selectedId) : Sales.FirstOrDefault();
        Status = $"{Sales.Count:N0} transaksi pada halaman ini.";
        OnPropertyChanged(nameof(PageLabel));
        PreviousPageCommand.RaiseCanExecuteChanged(); NextPageCommand.RaiseCanExecuteChanged();
    }

    private void LoadDetails()
    {
        SelectedItems.Clear();
        if (_selectedSale is null) return;
        var full = _sales.GetSale(_selectedSale.Id);
        if (full is null) return;

        _selectedSale = full;
        OnPropertyChanged(nameof(SelectedSale));
        OnPropertyChanged(nameof(CanVoid));
        OnPropertyChanged(nameof(CanReturn));
        foreach (var item in full.Items) SelectedItems.Add(item);
    }

    private void Print()
    {
        if (SelectedSale is null) return;
        _receipt.Print(SelectedSale, reprint: true);
    }

    private void SavePdf()
    {
        if (SelectedSale is null) return;
        _dialogs.SaveReceiptPdf(SelectedSale, $"Struk-{SelectedSale.Number}.pdf", reprint: true);
    }

    private void Void()
    {
        if (SelectedSale is null) return;
        using var approval = _dialogs.ApproveAction("sale-correction",SelectedSale.Number);
        if (approval is null) return;
        if (!_dialogs.Confirm(
                $"Batalkan transaksi {SelectedSale.Number} sebesar {Money.Format(SelectedSale.Total)}?\n\n" +
                "Stok akan dikembalikan dan transaksi ditandai batal.", "Batalkan Transaksi")) return;

        try
        {
            _sales.VoidSale(SelectedSale.Id, "Dibatalkan oleh pemilik");
            Status = $"Transaksi {SelectedSale.Number} dibatalkan.";
            Refresh();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Batalkan Transaksi");
        }
    }

    private void Return()
    {
        if (SelectedSale is null) return;
        using var approval = _dialogs.ApproveAction("sale-correction",SelectedSale.Number);
        if (approval is null) return;

        var dialog = new Views.ReturnDialog(SelectedSale)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var result = _sales.CreateReturn(SelectedSale.Id, dialog.SelectedQuantities,
                dialog.Restock, dialog.Note);
            Status = $"Retur {SelectedSale.Number} dicatat. Pengembalian {Money.Format(result.RefundAmount)}.";
            Refresh();
            _dialogs.Info(
                $"Retur berhasil dicatat.\n\nPengembalian dana: {Money.Format(result.RefundAmount)}\n" +
                $"Tunai: {Money.Format(result.CashRefund)}\nNontunai (kembalikan manual): {Money.Format(result.NonCashRefund)}\n" +
                (result.Restocked ? "Barang dikembalikan ke stok." : "Barang ditandai tidak kembali ke stok."),
                "Retur Transaksi");
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Retur Transaksi");
        }
    }
}
