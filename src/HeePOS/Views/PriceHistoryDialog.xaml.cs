using System.Windows;
using HeePOS.Data;
using HeePOS.Models;

namespace HeePOS.Views;

public partial class PriceHistoryDialog : Window
{
    private readonly long _productId;
    private int _page;
    public PriceHistoryDialog(Product product)
    {
        InitializeComponent();
        _productId = product.Id;
        ProductText.Text = $"RIWAYAT HARGA · {product.Name} ({product.Barcode})";
        LoadPage();
    }
    private void LoadPage()
    {
        var rows = new PriceHistoryRepository().GetPage(_productId, _page * 100, 101);
        NextButton.IsEnabled = rows.Count > 100;
        HistoryGrid.ItemsSource = rows.Take(100).ToList();
        PreviousButton.IsEnabled = _page > 0;
        PageText.Text = $"Halaman {_page + 1} · {Math.Min(rows.Count, 100)} catatan";
    }
    private void Previous_Click(object sender, RoutedEventArgs e) { if (_page > 0) { _page--; LoadPage(); } }
    private void Next_Click(object sender, RoutedEventArgs e) { _page++; LoadPage(); }
}
