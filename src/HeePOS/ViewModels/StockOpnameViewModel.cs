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
    private StockOpname? _selected;
    private string _status = "";

    public StockOpnameViewModel(StockOpnameRepository opnames, ProductRepository products,
        DialogService dialogs)
    {
        _opnames = opnames;
        _products = products;
        _dialogs = dialogs;
        NewCommand = new RelayCommand(NewOpname);
        RefreshCommand = new RelayCommand(Refresh);
        DetailCommand = new RelayCommand(ShowDetail, () => Selected is not null);
        Refresh();
    }

    public ObservableCollection<StockOpname> Sessions { get; } = new();
    public RelayCommand NewCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand DetailCommand { get; }

    public StockOpname? Selected { get => _selected; set => Set(ref _selected, value); }
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh()
    {
        Sessions.Clear();
        foreach (var session in _opnames.GetAll()) Sessions.Add(session);
        Status = $"{Sessions.Count:N0} sesi opname.";
    }

    private void NewOpname()
    {
        var products = _products.GetAll();
        if (products.Count == 0)
        {
            _dialogs.Info("Belum ada produk untuk dihitung.", "Stok Opname");
            return;
        }

        var dialog = new StockOpnameDialog(products, _opnames, _dialogs)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("Stok opname disimpan dan stok telah disesuaikan.", "Stok Opname");
        }
    }

    private void ShowDetail()
    {
        if (Selected is null) return;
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
