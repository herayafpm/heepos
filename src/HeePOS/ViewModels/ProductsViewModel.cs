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
        PreviousPageCommand = new RelayCommand(() => { _pageIndex--; LoadPage(); }, () => _pageIndex > 0);
        NextPageCommand = new RelayCommand(() => { _pageIndex++; LoadPage(); }, () => _hasNext);
        Refresh();
    }

    public ObservableCollection<Product> Products { get; } = new();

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

    public void Refresh()
    {
        _pageIndex = 0;
        LoadPage();
    }

    private void LoadPage()
    {
        var selectedId = SelectedProduct?.Id ?? 0;
        var list = _products.GetAll(IncludeInactive, SearchText.Trim(), PageSize + 1, _pageIndex * PageSize);
        _hasNext = list.Count > PageSize;
        if (_hasNext) list.RemoveAt(PageSize);
        OnPropertyChanged(nameof(PageLabel));
        PreviousPageCommand.RaiseCanExecuteChanged(); NextPageCommand.RaiseCanExecuteChanged();
        Products.Clear();
        foreach (var product in list) Products.Add(product);
        SelectedProduct = selectedId > 0 ? Products.FirstOrDefault(p => p.Id == selectedId) : null;
    }

    private void NewProduct() => OpenEditor(null);

    private void ShowPriceHistory()
    {
        if (SelectedProduct is null) return;
        try { new PriceHistoryDialog(SelectedProduct) { Owner = Application.Current.MainWindow }.ShowDialog(); }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Riwayat Harga"); }
    }

    private void EditProduct()
    {
        if (SelectedProduct is null) return;
        if (!_dialogs.RequireOwner()) return;
        OpenEditor(SelectedProduct);
    }

    private void OpenEditor(Product? product)
    {
        var categories = _products.GetCategories();
        var dialog = new ProductEditorDialog(product, _products, categories)
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true) return;

        Status = product is null ? "Produk baru ditambahkan." : "Perubahan produk disimpan.";
        Refresh();
        if (dialog.SavedProduct is not null)
            SelectedProduct = Products.FirstOrDefault(p => p.Id == dialog.SavedProduct.Id);
    }

    private void ToggleActive()
    {
        if (SelectedProduct is null) return;
        if (!_dialogs.RequireOwner()) return;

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
        if (!_dialogs.RequireOwner()) return;
        var dialog = new CategoryManagerDialog(_products)
        {
            Owner = Application.Current.MainWindow
        };
        dialog.ShowDialog();
        Refresh();
        Status = "Kategori diperbarui.";
    }

    private void ImportExcel()
    {
        if (!_dialogs.RequireOwner()) return;
        var path = _dialogs.PickFile("File Excel (*.xlsx)|*.xlsx", "Impor Produk dari Excel");
        if (path is null) return;

        try
        {
            var result = BackgroundOperationWindow.Run(Application.Current?.MainWindow, "Impor Produk",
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
