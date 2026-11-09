using System.Collections.ObjectModel;
using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class StockViewModel : ObservableObject, IRefreshable
{
    private readonly ProductRepository _products;
    private readonly DialogService _dialogs;

    private string _searchText = "";
    private Product? _selectedProduct;
    private string _status = "";

    public StockViewModel(ProductRepository products, DialogService dialogs)
    {
        _products = products;
        _dialogs = dialogs;

        StockInCommand = new RelayCommand(OpenStockIn, () => SelectedProduct is not null);
        AdjustCommand = new RelayCommand(OpenAdjust, () => SelectedProduct is not null);
        RefreshCommand = new RelayCommand(Refresh);
        Refresh();
    }

    public ObservableCollection<Product> Products { get; } = new();
    public ObservableCollection<ProductBatch> Batches { get; } = new();
    public ObservableCollection<ProductBatch> ExpiringSoon { get; } = new();
    public ObservableCollection<StockMovement> Movements { get; } = new();

    public RelayCommand StockInCommand { get; }
    public RelayCommand AdjustCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) Refresh(); }
    }

    public Product? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (!Set(ref _selectedProduct, value)) return;
            OnPropertyChanged(nameof(SelectedProductLabel));
            LoadDetails();
        }
    }

    public string SelectedProductLabel => SelectedProduct?.Name ?? "Belum dipilih";
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh()
    {
        var selectedId = SelectedProduct?.Id ?? 0;
        var query = SearchText.Trim();
        var list = _products.GetAll();
        if (query.Length > 0)
            list = list.Where(p =>
                p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        Products.Clear();
        foreach (var product in list) Products.Add(product);

        SelectedProduct = selectedId > 0
            ? Products.FirstOrDefault(p => p.Id == selectedId)
            : null;

        ExpiringSoon.Clear();
        foreach (var batch in _products.GetBatches(null)
                     .Where(b => b.ExpiryDate.HasValue && b.ExpiryDate.Value.Date <= DateTime.Today.AddDays(30)))
            ExpiringSoon.Add(batch);

        LoadDetails();
    }

    private void LoadDetails()
    {
        Batches.Clear();
        Movements.Clear();

        if (SelectedProduct is null) return;

        foreach (var batch in _products.GetBatches(SelectedProduct.Id)) Batches.Add(batch);
        foreach (var movement in _products.GetMovements(300)
                     .Where(m => m.ProductId == SelectedProduct.Id)) Movements.Add(movement);

        Status = $"Stok {SelectedProduct.Name}: {SelectedProduct.Stock:N0} {SelectedProduct.Unit}";
    }

    private void OpenStockIn()
    {
        if (SelectedProduct is null) return;
        var dialog = new StockInDialog(SelectedProduct, _products)
        {
            Owner = Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true) return;

        var id = SelectedProduct.Id;
        Refresh();
        SelectedProduct = Products.FirstOrDefault(p => p.Id == id);
        Status = "Stok masuk berhasil dicatat.";
    }

    private void OpenAdjust()
    {
        if (SelectedProduct is null) return;
        var dialog = new StockAdjustDialog(SelectedProduct, _products, _dialogs)
        {
            Owner = Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true) return;

        var id = SelectedProduct.Id;
        Refresh();
        SelectedProduct = Products.FirstOrDefault(p => p.Id == id);
        Status = "Koreksi stok berhasil dicatat.";
    }
}
