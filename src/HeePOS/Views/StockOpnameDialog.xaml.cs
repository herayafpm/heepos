using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Views;

public sealed class OpnameRow : ObservableObject
{
    private long _physicalStock;

    public OpnameRow(Product product)
    {
        Product = product;
        _physicalStock = product.Stock;
    }

    public Product Product { get; }
    public string Barcode => Product.Barcode;
    public string Name => Product.Name;
    public long SystemStock => Product.Stock;

    public long PhysicalStock
    {
        get => _physicalStock;
        set
        {
            var clamped = Math.Max(0, value);
            if (!Set(ref _physicalStock, clamped)) return;
            OnPropertyChanged(nameof(Difference));
        }
    }

    public long Difference => PhysicalStock - SystemStock;
}

public partial class StockOpnameDialog : Window
{
    private readonly StockOpnameRepository _opnames;
    private readonly ICollectionView _view;

    public StockOpnameDialog(IEnumerable<Product> products, StockOpnameRepository opnames)
    {
        InitializeComponent();
        _opnames = opnames;
        Rows = new ObservableCollection<OpnameRow>(products.Select(p => new OpnameRow(p)));
        foreach (var row in Rows) row.PropertyChanged += Row_PropertyChanged;
        _view = CollectionViewSource.GetDefaultView(Rows);
        _view.Filter = FilterRow;
        RowsGrid.ItemsSource = _view;
        DataContext = this;
        UpdateSummary();
        Loaded += (_, _) => SearchBox.Focus();
    }

    public ObservableCollection<OpnameRow> Rows { get; }

    private bool FilterRow(object item)
    {
        if (item is not OpnameRow row) return false;
        var query = SearchBox.Text.Trim();
        return query.Length == 0 ||
               row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               row.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_view is null) return;
        _view.Refresh();
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OpnameRow.Difference)) UpdateSummary();
    }

    private void UpdateSummary()
    {
        var changed = Rows.Count(r => r.Difference != 0);
        var difference = Rows.Sum(r => r.Difference);
        SummaryText.Text = $"{Rows.Count:N0} produk · {changed:N0} berubah · selisih {difference:+#,0;-#,0;0}";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorText.Text = "";
            var changed = Rows.Where(r => r.Difference != 0)
                .ToDictionary(r => r.Product.Id, r => r.PhysicalStock);
            if (changed.Count == 0)
            {
                MessageBox.Show("Tidak ada perbedaan stok. Tidak ada yang perlu disimpan.",
                    "Stok Opname", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var totalDifference = Rows.Where(r => r.Difference != 0).Sum(r => r.Difference);
            if (MessageBox.Show(
                    $"Simpan opname?\n\n{changed.Count:N0} produk akan disesuaikan.\n" +
                    $"Total selisih qty: {totalDifference:+#,0;-#,0;0}",
                    "Stok Opname", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            _opnames.Commit(changed, NoteBox.Text.Trim());
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
        }
    }
}
