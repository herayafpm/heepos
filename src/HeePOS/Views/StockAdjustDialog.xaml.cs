using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class StockAdjustDialog : Window
{
    private readonly ProductRepository _products;
    private readonly Product _product;
    private readonly DialogService _dialogs;

    public StockAdjustDialog(Product product, ProductRepository products, DialogService dialogs)
    {
        InitializeComponent();
        _products = products;
        _product = product;
        _dialogs = dialogs;
        ProductText.Text = $"{product.Name} • {product.Barcode}";
        CurrentStockText.Text = $"Stok sistem: {product.Stock:N0} {product.Unit}";
        PhysicalBox.Text = product.Stock.ToString("N0");
        Loaded += (_, _) =>
        {
            PhysicalBox.Focus();
            PhysicalBox.SelectAll();
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            if (!Money.TryParse(PhysicalBox.Text, out var physical) || physical < 0)
                throw new InvalidOperationException("Stok fisik tidak valid.");

            var delta = physical - _product.Stock;
            if (delta == 0)
                throw new InvalidOperationException("Stok fisik sama dengan stok sistem, tidak ada perubahan.");

            if (string.IsNullOrWhiteSpace(ReasonBox.Text))
                throw new InvalidOperationException("Alasan koreksi wajib diisi.");

            if (!_dialogs.RequireManager()) return;

            _products.AdjustStock(_product.Id, delta, ReasonBox.Text.Trim());
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("stock.adjust", "Gagal menyimpan koreksi stok", ex);
            ErrorText.Text = ex.Message;
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }
}
