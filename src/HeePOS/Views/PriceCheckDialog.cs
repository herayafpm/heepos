using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

/// <summary>Popup cek harga: menampilkan harga barang tanpa memasukkannya ke keranjang.</summary>
public static class PriceCheckDialog
{
    public static void Open(CashierViewModel viewModel)
    {
        var scan = new TextBox { Height = 44, FontSize = 18 };
        Placeholder.SetText(scan, "Scan barcode atau ketik nama barang, lalu Enter");
        var result = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var body = new DockPanel();
        DockPanel.SetDock(scan, Dock.Top);
        body.Children.Add(scan);
        body.Children.Add(new ScrollViewer { Content = result, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        scan.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Show(result, viewModel.LookupPrice(scan.Text));
            scan.SelectAll();
        };
        scan.Loaded += (_, _) => scan.Focus();
        DetailWindow.Open("Cek harga", body, null, 520, 520);
    }

    private static void Show(StackPanel panel, Product? product)
    {
        panel.Children.Clear();
        if (product is null)
        {
            Add(panel, "Barang tidak ditemukan.", 16);
            return;
        }

        var unit = product.SaleUnit;
        Add(panel, product.Name, 20, FontWeights.SemiBold);
        Add(panel, $"{Money.Format(unit?.SellPrice ?? product.SellPrice)} / {unit?.Name ?? product.Unit}", 34, FontWeights.Bold);
        Add(panel, product.IsStockless ? "Jasa" : $"Stok: {product.Stock:N0} {product.Unit}", 14);

        var others = new ProductUnitRepository().GetAll(product.Id).Where(u => u.IsActive && u.Id != unit?.Id).ToList();
        if (others.Count > 0)
        {
            Add(panel, "Satuan lain", 14, FontWeights.SemiBold, 12);
            foreach (var other in others)
                Add(panel, $"{other.Name} (isi {other.Factor:N0}): {Money.Format(other.SellPrice)}", 14);
        }

        var today = DateTime.Today;
        var rules = RetailPricing.Rules(product.Id)
            .Where(r => r.Active && r.Starts.Date <= today && r.Ends.Date >= today).ToList();
        if (rules.Count > 0)
        {
            Add(panel, "Harga grosir / promo berjalan", 14, FontWeights.SemiBold, 12);
            foreach (var rule in rules) Add(panel, rule.Label, 14);
        }
    }

    private static void Add(StackPanel panel, string text, double size, FontWeight? weight = null, double top = 2)
        => panel.Children.Add(new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0)
        });
}
