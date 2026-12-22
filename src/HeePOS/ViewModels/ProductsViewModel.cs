using System.Collections.ObjectModel;
using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class ProductsViewModel : ObservableObject, IRefreshable
{
    private readonly ProductRepository _products;
    private readonly ExcelService _excel;
    private readonly DialogService _dialogs;

    private string _searchText = "";
    private bool _includeInactive;
    private Product? _selectedProduct;
    private string _status = "";
    private const int PageSize = 100;
    private int _pageIndex;
    private bool _hasNext;
    private bool _loading;
    private int _loadVersion;
    private readonly object _loadGate = new();
    private CancellationTokenSource? _loadCancellation;

    public ProductsViewModel(ProductRepository products, ExcelService excel, DialogService dialogs)
    {
        _products = products;
        _excel = excel;
        _dialogs = dialogs;

        NewCommand = new RelayCommand(NewProduct);
        EditCommand = new RelayCommand(EditProduct, () => SelectedProduct is not null);
        PriceHistoryCommand = new RelayCommand(ShowPriceHistory, () => SelectedProduct is not null);
        ToggleActiveCommand = new RelayCommand(ToggleActive, () => SelectedProduct is not null);
        CategoriesCommand = new RelayCommand(OpenCategories);
        ImportCommand = new RelayCommand(ImportExcel);
        TemplateCommand = new RelayCommand(SaveTemplate);
        RefreshCommand = new RelayCommand(Refresh);
        PreviousPageCommand = new RelayCommand(() => { if (_loading) return; _pageIndex--; LoadPage(); }, () => _pageIndex > 0 && !_loading);
        NextPageCommand = new RelayCommand(() => { if (_loading) return; _pageIndex++; LoadPage(); }, () => _hasNext && !_loading);
        Refresh();
    }

    public ObservableCollection<Product> Products { get; } = new();

    /// <summary>Tugas pemuatan halaman terakhir; selesai juga saat permintaan dibatalkan atau gagal.</summary>
    public Task PendingLoad { get; private set; } = Task.CompletedTask;

    public RelayCommand NewCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand PriceHistoryCommand { get; }
    public RelayCommand ToggleActiveCommand { get; }
    public RelayCommand CategoriesCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand TemplateCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public string PageLabel => $"Halaman {_pageIndex + 1}";

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) Refresh(); }
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set { if (Set(ref _includeInactive, value)) Refresh(); }
    }

    public Product? SelectedProduct
    {
        get => _selectedProduct;
        set => Set(ref _selectedProduct, value);
    }

    public string Status { get => _status; set => Set(ref _status, value); }

    public void Refresh() => _ = RefreshAsync();

    private Task RefreshAsync()
    {
        _pageIndex = 0;
        return LoadPage();
    }

    private Task LoadPage()
    {
        var selectedId = SelectedProduct?.Id ?? 0;
        var includeInactive = IncludeInactive;
        var query = SearchText.Trim();
        var offset = _pageIndex * PageSize;
        var cancellation = new CancellationTokenSource();
        lock (_loadGate)
        {
            var previous = _loadCancellation;
            _loadCancellation = cancellation;
            previous?.Cancel();
        }
        var version = Interlocked.Increment(ref _loadVersion);
        _loading = true;
        OnPropertyChanged(nameof(PageLabel));
        PreviousPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
        PendingLoad = LoadPageCoreAsync(version, includeInactive, query, offset, selectedId, cancellation);
        return PendingLoad;
    }

    private async Task LoadPageCoreAsync(int version, bool includeInactive, string query, int offset,
        long selectedId, CancellationTokenSource cancellation)
    {
        try
        {
            var token = cancellation.Token;
            var list = await Task.Run(
                () => _products.GetAll(includeInactive, query, PageSize + 1, offset, token), token);
            if (cancellation.IsCancellationRequested || version != _loadVersion) return;
            _hasNext = list.Count > PageSize;
            if (_hasNext) list.RemoveAt(PageSize);
            Products.Clear();
            foreach (var product in list) Products.Add(product);
            SelectedProduct = selectedId > 0 ? Products.FirstOrDefault(p => p.Id == selectedId) : null;
        }
        catch (OperationCanceledException)
        {
            // Permintaan yang lebih baru sudah mengambil alih; jangan menimpa halaman.
        }
        catch (Exception ex)
        {
            if (version == _loadVersion) Status = "Gagal memuat produk: " + ex.Message;
        }
        finally
        {
            if (version == _loadVersion)
            {
                _loading = false;
                PreviousPageCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
            }
            lock (_loadGate)
            {
                if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
                cancellation.Dispose();
            }
        }
    }

    private async void NewProduct() => await OpenEditorAsync(null);

    private void ShowPriceHistory()
    {
        if (SelectedProduct is null) return;
        try { new PriceHistoryDialog(SelectedProduct) { Owner = AppWindows.Owner }.ShowDialog(); }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Riwayat Harga"); }
    }

    private async void EditProduct()
    {
        if (SelectedProduct is null) return;
        if (!_dialogs.RequireManager()) return;
        await OpenEditorAsync(SelectedProduct);
    }

    private async Task OpenEditorAsync(Product? product)
    {
        var categories = _products.GetCategories();
        var dialog = new ProductEditorDialog(product, _products, categories)
        {
            Owner = AppWindows.Owner
        };

        if (dialog.ShowDialog() != true) return;

        Status = product is null ? "Produk baru ditambahkan." : "Perubahan produk disimpan.";
        await RefreshAsync();
        if (dialog.SavedProduct is not null)
            SelectedProduct = Products.FirstOrDefault(p => p.Id == dialog.SavedProduct.Id);
    }

    private void ToggleActive()
    {
        if (SelectedProduct is null) return;
        if (!_dialogs.RequireManager()) return;

        try
        {
            var activate = !SelectedProduct.IsActive;
            if (!activate && !_dialogs.Confirm(
                    $"Nonaktifkan \"{SelectedProduct.Name}\"? Produk tidak akan muncul di kasir.",
                    "Nonaktifkan Produk")) return;

            _products.SetActive(SelectedProduct.Id, activate);
            Status = activate ? "Produk diaktifkan kembali." : "Produk dinonaktifkan.";
            Refresh();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Produk");
        }
    }

    private void OpenCategories()
    {
        if (!_dialogs.RequireManager()) return;
        var dialog = new CategoryManagerDialog(_products)
        {
            Owner = AppWindows.Owner
        };
        dialog.ShowDialog();
        Refresh();
        Status = "Kategori diperbarui.";
    }

    private void ImportExcel()
    {
        if (!_dialogs.RequireManager()) return;
        var path = _dialogs.PickFile("File Excel (*.xlsx)|*.xlsx", "Impor Produk dari Excel");
        if (path is null) return;

        try
        {
            var result = BackgroundOperationWindow.Run(AppWindows.Owner, "Impor Produk",
                (progress, cancellation) => _excel.Import(path, cancellation, progress));
            Refresh();
            SelectedProduct = null;

            var message = $"Ditambahkan: {result.Added}\nDiperbarui: {result.Updated}\nDilewati: {result.Skipped}";
            if (result.Errors.Count > 0)
                message += "\n\nMasalah:\n" + string.Join("\n", result.Errors.Take(15));
            if (result.Notes.Count > 0)
                message += "\n\nCatatan:\n" + string.Join("\n", result.Notes);

            _dialogs.Info(message, "Hasil Impor Excel");
        }
        catch (OperationCanceledException)
        {
            Status = "Impor dibatalkan. Tidak ada perubahan produk yang disimpan.";
        }
        catch (Exception ex)
        {
            _dialogs.Error("Impor gagal: " + ex.Message, "Impor Excel");
        }
    }

    private void SaveTemplate()
    {
        var path = _dialogs.SaveFile("File Excel (*.xlsx)|*.xlsx", "template-produk.xlsx",
            "Simpan Template Excel");
        if (path is null) return;
        try
        {
            ExcelService.WriteTemplate(path);
            _dialogs.Info("Template berhasil disimpan:\n" + path, "Template Excel");
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Template Excel");
        }
    }
}
