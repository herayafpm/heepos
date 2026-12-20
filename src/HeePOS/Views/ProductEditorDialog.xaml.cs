using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class ProductEditorDialog : Window
{
    private readonly ProductRepository _products;
    private readonly Product _product;
    private readonly bool _isNew;

    public ProductEditorDialog(Product? existing, ProductRepository products, IEnumerable<string> categories)
    {
        InitializeComponent();
        _products = products;
        _isNew = existing is null || existing.Id == 0;
        _product = existing?.Clone() ?? new Product();
        Title = _isNew ? "Tambah Produk" : "Ubah Produk";
        HeaderText.Text = Title;
        UnitsButton.IsEnabled = !_isNew;
        UnitsButton.ToolTip = _isNew ? "Simpan produk terlebih dahulu, lalu buka Ubah Produk untuk menambah satuan." : null;

        var categoryList = categories.ToList();
        if (!string.IsNullOrWhiteSpace(_product.Category) &&
            !categoryList.Any(c => string.Equals(c, _product.Category, StringComparison.OrdinalIgnoreCase)))
            categoryList.Add(_product.Category);
        CategoryBox.ItemsSource = categoryList;

        if (_isNew)
        {
            StockBox.Text = "";
            MinStockBox.Text = "";
        }
        else
        {
            BarcodeBox.Text = _product.Barcode;
            ScalePluBox.Text = _product.ScalePlu;
            NameBox.Text = _product.Name;
            CategoryBox.Text = _product.Category;
            UnitBox.Text = _product.Unit;
            CostBox.Text = _product.CostPrice.ToString("N0");
            SellBox.Text = _product.SellPrice.ToString("N0");
            StockBox.Text = _product.Stock.ToString("N0");
            StockBox.IsEnabled = false;
            MinStockBox.Text = _product.MinStock.ToString("N0");
            TrackExpiryCheck.IsChecked = _product.TrackExpiry;
            FavoriteCheck.IsChecked = _product.IsFavorite;
            StocklessCheck.IsChecked = _product.IsStockless;
            StockHint.Visibility = Visibility.Visible;
        }

        Stockless_Changed(this, new RoutedEventArgs());
        ScalePluBox.TextChanged += (_, _) => UpdateScaleCostHint();
        CostBox.TextChanged += (_, _) => UpdateScaleCostHint();
        UnitBox.TextChanged += (_, _) => UpdateScaleCostHint();
        UpdateScaleCostHint();
        Loaded += (_, _) => BarcodeBox.Focus();
    }

    private void Stockless_Changed(object sender, RoutedEventArgs e)
    {
        var stocked = StocklessCheck.IsChecked != true;
        StockBox.IsEnabled = stocked && _isNew;
        MinStockBox.IsEnabled = stocked;
        TrackExpiryCheck.IsEnabled = stocked;
        if (!stocked) TrackExpiryCheck.IsChecked = false;
    }

    // Cost is stored as whole rupiah per base unit, so a weighed (gram) product cannot
    // hold a fractional per-gram cost such as Rp82,5/gram (Rp82.500/kg).
    private void UpdateScaleCostHint()
    {
        var weighed = !string.IsNullOrWhiteSpace(ScalePluBox.Text) &&
            string.Equals((UnitBox.Text ?? "").Trim(), "gram", StringComparison.OrdinalIgnoreCase);
        if (!weighed) { ScaleCostHint.Visibility = Visibility.Collapsed; return; }

        var text = "Produk timbangan: harga beli dihitung per gram dan harus bilangan bulat.";
        if (Money.TryParse(CostBox.Text, out var cost) && cost > 0)
            text += $" Harga beli ini setara {Money.Format(checked(cost * 1000))}/kg. Untuk harga per kg lain, " +
                    "bagi 1.000 lalu bulatkan; selisih maksimum Rp500/kg (laba kotor ikut bergeser sebesar itu).";
        else
            text += " Harga beli per kg dibagi 1.000 lalu dibulatkan; selisih maksimum Rp500/kg.";
        ScaleCostHint.Text = text;
        ScaleCostHint.Visibility = Visibility.Visible;
    }

    public Product? SavedProduct { get; private set; }

    private void Units_Click(object sender, RoutedEventArgs e)
    {
        ProductUnitsDialog.Show(_product, this);
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        BarcodeBox.Text = "P" + DateTime.Now.ToString("yyMMddHHmmss");
        BarcodeBox.CaretIndex = BarcodeBox.Text.Length;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            HideError();
            var barcode = BarcodeBox.Text.Trim();
            var name = NameBox.Text.Trim();
            if (barcode.Length == 0) throw new InvalidOperationException("Barcode wajib diisi.");
            if (name.Length == 0) throw new InvalidOperationException("Nama produk wajib diisi.");

            if (!Money.TryParse(SellBox.Text, out var sell) || sell <= 0)
                throw new InvalidOperationException("Harga jual harus lebih dari nol.");

            var cost = Money.ParseOptional(CostBox.Text, "Harga beli");
            var stock = Money.ParseOptional(StockBox.Text, "Stok");
            var minStock = Money.ParseOptional(MinStockBox.Text, "Stok minimum");

            _product.Barcode = barcode;
            _product.ScalePlu = (ScalePluBox.Text ?? "").Trim();
            _product.Name = name;
            _product.Category = (CategoryBox.Text ?? "").Trim();
            _product.Unit = string.IsNullOrWhiteSpace(UnitBox.Text) ? "pcs" : UnitBox.Text.Trim();
            _product.CostPrice = cost;
            _product.SellPrice = sell;
            _product.MinStock = Math.Max(0, minStock);
            _product.TrackExpiry = TrackExpiryCheck.IsChecked == true;
            _product.IsFavorite = FavoriteCheck.IsChecked == true;
            _product.IsStockless = StocklessCheck.IsChecked == true;
            if (_isNew)
            {
                _product.Stock = Math.Max(0, stock);
                _product.IsActive = true;
            }

            _products.Save(_product);
            SavedProduct = _product;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("product.editor", "Gagal menyimpan produk", ex);
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void HideError() => ErrorPanel.Visibility = Visibility.Collapsed;
}
