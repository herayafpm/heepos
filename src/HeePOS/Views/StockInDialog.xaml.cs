using System.Windows;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class StockInDialog : Window
{
    private readonly ProductRepository _products;
    private readonly Product _product;

    public StockInDialog(Product product, ProductRepository products)
    {
        InitializeComponent();
        _products = products;
        _product = product;
        ProductText.Text = $"{product.Name} • {product.Barcode}";
        CurrentStockText.Text = $"Stok saat ini: {product.Stock:N0} {product.Unit} • " +
                                $"Harga beli rata-rata: {Money.Format(product.CostPrice)}";
        CostBox.Text = product.CostPrice > 0 ? product.CostPrice.ToString("N0") : "";
        SupplierBox.ItemsSource = new SupplierRepository().GetAll();
        Loaded += (_, _) => QtyBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            if (!Money.TryParse(QtyBox.Text, out var qty) || qty <= 0)
                throw new InvalidOperationException("Jumlah stok masuk harus lebih dari nol.");

            if (!Money.TryParse(CostBox.Text, out var cost) || cost <= 0)
                throw new InvalidOperationException("Harga beli per satuan wajib diisi.");

            if (ExpiryPicker.SelectedDate.HasValue && !_product.TrackExpiry)
            {
                _product.TrackExpiry = true;
                _products.Save(_product);
            }

            _products.StockIn(_product.Id, qty, cost, SupplierBox.Text.Trim(),
                ExpiryPicker.SelectedDate, NoteBox.Text.Trim());
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }
}
