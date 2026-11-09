using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public sealed class PoDraftLine : ObservableObject
{
    private long _qty;
    private long _unitCost;

    public long ProductId { get; init; }
    public string Barcode { get; init; } = "";
    public string Name { get; init; } = "";

    public long Qty
    {
        get => _qty;
        set
        {
            if (!Set(ref _qty, Math.Max(0, value))) return;
            OnPropertyChanged(nameof(Total));
        }
    }

    public long UnitCost
    {
        get => _unitCost;
        set
        {
            if (!Set(ref _unitCost, Math.Max(0, value))) return;
            OnPropertyChanged(nameof(Total));
        }
    }

    public long Total => Qty * UnitCost;
}

public partial class PurchaseOrderDialog : Window
{
    private readonly PurchaseOrderRepository _orders;
    private readonly IReadOnlyList<Product> _products;
    private readonly PurchaseOrder? _existing;
    private readonly List<Supplier> _suppliers;

    public PurchaseOrderDialog(PurchaseOrder? existing, IReadOnlyList<Supplier> suppliers,
        IReadOnlyList<Product> products, PurchaseOrderRepository orders)
    {
        InitializeComponent();
        _existing = existing;
        _suppliers = suppliers.ToList();
        _products = products;
        _orders = orders;

        SupplierBox.ItemsSource = _suppliers;
        OrderDatePicker.SelectedDate = existing?.OrderDate.Date ?? DateTime.Today;
        ExpectedDatePicker.SelectedDate = existing?.ExpectedDate;
        NoteBox.Text = existing?.Note ?? "";
        foreach (var line in Lines) line.PropertyChanged += Line_PropertyChanged;

        if (existing is null)
        {
            SupplierBox.SelectedIndex = _suppliers.Count > 0 ? 0 : -1;
            NumberText.Text = "Nomor dibuat otomatis setelah disimpan.";
        }
        else
        {
            HeaderText.Text = "UBAH PURCHASE ORDER";
            NumberText.Text = existing.Number;
            SupplierBox.SelectedItem = _suppliers.FirstOrDefault(s => s.Id == existing.SupplierId);
            foreach (var item in existing.Items)
            {
                var line = new PoDraftLine
                {
                    ProductId = item.ProductId,
                    Barcode = item.Barcode,
                    Name = item.Name,
                    Qty = item.Qty,
                    UnitCost = item.UnitCost
                };
                line.PropertyChanged += Line_PropertyChanged;
                Lines.Add(line);
            }
        }

        ItemsGrid.ItemsSource = Lines;
        RefreshSearch();
        UpdateTotal();
        Loaded += (_, _) => SearchBox.Focus();
    }

    public ObservableCollection<PoDraftLine> Lines { get; } = new();

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_products is null) return;
        RefreshSearch();
    }

    private void RefreshSearch()
    {
        if (_products is null) return;
        var query = (SearchBox.Text ?? "").Trim();
        var list = query.Length == 0
            ? _products.Take(20)
            : _products.Where(p =>
                    p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Take(20);
        ProductBox.ItemsSource = list.ToList();
        ProductBox.SelectedIndex = ProductBox.Items.Count > 0 ? 0 : -1;
    }

    private void Product_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ProductBox.SelectedItem is Product product)
        {
            if (string.IsNullOrWhiteSpace(CostBox.Text))
                CostBox.Text = product.CostPrice > 0 ? product.CostPrice.ToString("N0") : "";
            if (string.IsNullOrWhiteSpace(QtyBox.Text)) QtyBox.Text = "1";
        }
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        if (ProductBox.SelectedItem is not Product product)
        {
            ErrorText.Text = "Pilih barang terlebih dahulu.";
            return;
        }
        if (!Money.TryParse(QtyBox.Text, out var qty) || qty <= 0)
        {
            ErrorText.Text = "Qty harus lebih dari nol.";
            return;
        }
        if (!Money.TryParse(CostBox.Text, out var cost) || cost <= 0)
        {
            ErrorText.Text = "Harga beli harus lebih dari nol.";
            return;
        }

        var line = Lines.FirstOrDefault(l => l.ProductId == product.Id);
        if (line is not null)
        {
            line.Qty += qty;
        }
        else
        {
            line = new PoDraftLine
            {
                ProductId = product.Id,
                Barcode = product.Barcode,
                Name = product.Name,
                Qty = qty,
                UnitCost = cost
            };
            line.PropertyChanged += Line_PropertyChanged;
            Lines.Add(line);
        }

        QtyBox.Text = "1";
        SearchBox.Text = "";
        RefreshSearch();
        UpdateTotal();
        SearchBox.Focus();
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is PoDraftLine line)
        {
            line.PropertyChanged -= Line_PropertyChanged;
            Lines.Remove(line);
            UpdateTotal();
        }
    }

    private void Line_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PoDraftLine.Total)) UpdateTotal();
    }

    private void UpdateTotal()
        => TotalText.Text = Money.Format(Lines.Sum(l => l.Total));

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorText.Text = "";
            if (SupplierBox.SelectedItem is not Supplier supplier)
                throw new InvalidOperationException("Pilih pemasok terlebih dahulu.");
            if (Lines.Count == 0)
                throw new InvalidOperationException("Tambahkan minimal satu barang.");
            if (Lines.Any(l => l.Qty <= 0 || l.UnitCost <= 0))
                throw new InvalidOperationException("Qty dan harga beli harus lebih dari nol.");

            var po = _existing ?? new PurchaseOrder();
            po.SupplierId = supplier.Id;
            po.OrderDate = OrderDatePicker.SelectedDate ?? DateTime.Today;
            po.ExpectedDate = ExpectedDatePicker.SelectedDate;
            po.Note = NoteBox.Text.Trim();
            po.Items = Lines.Select(l => new PurchaseOrderItem
            {
                ProductId = l.ProductId,
                Barcode = l.Barcode,
                Name = l.Name,
                Qty = l.Qty,
                UnitCost = l.UnitCost
            }).ToList();

            _orders.Save(po);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
        }
    }
}
