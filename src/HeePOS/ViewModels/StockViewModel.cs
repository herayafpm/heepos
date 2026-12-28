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
    private const int MovementPageSize = 100;
    private readonly List<long?> _movementCursors = [null];
    private int _movementPage;
    private bool _hasMoreMovements;
    private int _productPage;
    private bool _hasMoreProducts;
    private const int ProductPageSize = 100;

    public StockViewModel(ProductRepository products, DialogService dialogs)
    {
        _products = products;
        _dialogs = dialogs;

        ReceiveGoodsCommand = new RelayCommand(ReceiveGoods);
        StockInCommand = new RelayCommand(OpenStockIn, () => SelectedProduct is { IsStockless: false });
        AdjustCommand = new RelayCommand(OpenAdjust, () => SelectedProduct is { IsStockless: false });
        LossCommand = new RelayCommand(OpenLoss, () => SelectedProduct is not null);
        LossHistoryCommand = new RelayCommand(() => {
            try { OperationsDialogs.LossHistory(AppWindows.Owner!, _dialogs,
                new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today); }
            catch (Exception ex) { _dialogs.Error(ex.Message, "Kerugian stok"); }
        });
        RefreshCommand = new RelayCommand(Refresh);
        PreviousProductCommand = new RelayCommand(() => { _productPage--; LoadProducts(); }, () => _productPage > 0);
        NextProductCommand = new RelayCommand(() => { _productPage++; LoadProducts(); }, () => _hasMoreProducts);
        PreviousMovementCommand = new RelayCommand(() => { _movementPage--; LoadMovements(); }, () => _movementPage > 0);
        NextMovementCommand = new RelayCommand(() =>
        {
            _movementCursors.Add(Movements.Last().Id); _movementPage++; LoadMovements();
        }, () => _hasMoreMovements);
        Refresh();
    }

    public ObservableCollection<Product> Products { get; } = new();
    public ObservableCollection<ProductBatch> Batches { get; } = new();
    public ObservableCollection<ProductBatch> ExpiringSoon { get; } = new();
    public ObservableCollection<StockMovement> Movements { get; } = new();

    public RelayCommand StockInCommand { get; }
    public RelayCommand ReceiveGoodsCommand { get; }
    public RelayCommand AdjustCommand { get; }
    public RelayCommand LossCommand { get; }
    public RelayCommand LossHistoryCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand PreviousProductCommand { get; }
    public RelayCommand NextProductCommand { get; }
    public string ProductPageLabel => $"Halaman {_productPage + 1}";
    public RelayCommand PreviousMovementCommand { get; }
    public RelayCommand NextMovementCommand { get; }
    public string MovementPageLabel => $"Halaman {_movementPage + 1}";

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) { _productPage = 0; LoadProducts(); } }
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
        _productPage = 0;
        Reload();
    }

    /// <summary>Muat ulang tanpa pindah halaman, supaya barang di jendela detail tetap terpilih.</summary>
    private void Reload()
    {
        LoadProducts();
        ExpiringSoon.Clear();
        foreach (var batch in _products.GetBatches(expiresBefore: DateTime.Today.AddDays(31)))
            ExpiringSoon.Add(batch);
    }

    private void LoadProducts()
    {
        var selectedId = SelectedProduct?.Id ?? 0;
        var query = SearchText.Trim();
        var list = _products.GetAll(query: query, limit: ProductPageSize + 1, offset: _productPage * ProductPageSize);
        _hasMoreProducts = list.Count > ProductPageSize;
        if (_hasMoreProducts) list.RemoveAt(ProductPageSize);

        Products.Clear();
        foreach (var product in list) Products.Add(product);

        SelectedProduct = selectedId > 0
            ? Products.FirstOrDefault(p => p.Id == selectedId)
            : null;

        LoadDetails();
        OnPropertyChanged(nameof(ProductPageLabel));
        PreviousProductCommand.RaiseCanExecuteChanged(); NextProductCommand.RaiseCanExecuteChanged();
    }

    private void LoadDetails()
    {
        Batches.Clear();
        _movementCursors.Clear(); _movementCursors.Add(null); _movementPage = 0;
        LoadMovements();

        if (SelectedProduct is null) return;

        foreach (var batch in _products.GetBatches(SelectedProduct.Id)) Batches.Add(batch);

        Status = $"Stok {SelectedProduct.Name}: {SelectedProduct.Stock:N0} {SelectedProduct.Unit}";
    }

    private void LoadMovements()
    {
        Movements.Clear();
        var list = SelectedProduct is null ? new List<StockMovement>() :
            _products.GetMovements(MovementPageSize + 1, SelectedProduct.Id, _movementCursors[_movementPage]);
        _hasMoreMovements = list.Count > MovementPageSize;
        foreach (var movement in list.Take(MovementPageSize)) Movements.Add(movement);
        if (_movementCursors.Count > _movementPage + 1)
            _movementCursors.RemoveRange(_movementPage + 1, _movementCursors.Count - _movementPage - 1);
        OnPropertyChanged(nameof(MovementPageLabel));
        PreviousMovementCommand.RaiseCanExecuteChanged(); NextMovementCommand.RaiseCanExecuteChanged();
    }

    private void ReceiveGoods()
    {
        if (!_dialogs.RequireManager()) return;
        try
        {
            var count = ReceiveGoodsDialog.Show(_products, _dialogs);
            if (count == 0) return;
            Reload();
            Status = $"{count:N0} barang diterima ke stok.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Terima Barang"); }
    }

    private void OpenStockIn()
    {
        if (SelectedProduct is null) return;
        if (!_dialogs.RequireManager()) return;
        var dialog = new StockInDialog(SelectedProduct, _products)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        Reload();
        Status = "Stok masuk berhasil dicatat.";
    }

    private void OpenLoss()
    {
        if (SelectedProduct is null) return;
        try
        {
            OperatorSession.RequireManager();
            if (!OperationsDialogs.RecordLoss(AppWindows.Owner!, _dialogs, SelectedProduct)) return;
            Reload();
            Status = "Kerugian dicatat; stok dan batch sudah dikurangi.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Kerugian stok"); }
    }

    private void OpenAdjust()
    {
        if (SelectedProduct is null) return;
        var dialog = new StockAdjustDialog(SelectedProduct, _products, _dialogs)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        Reload();
        Status = "Koreksi stok berhasil dicatat.";
    }
}
