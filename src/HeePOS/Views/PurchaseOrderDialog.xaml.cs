using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls;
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

    public long? UnitId { get; init; }
    public string UnitName { get; init; } = "";
    public long UnitFactor { get; init; } = 1;
    public long ProductId { get; init; }
    public string Barcode { get; init; } = "";
    public string Name { get; init; } = "";

    public long Qty
    {
        get => _qty;
        set
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(Qty), "Qty tidak boleh negatif.");
            _ = checked(value * _unitCost);
            if (!Set(ref _qty, value)) return;
            OnPropertyChanged(nameof(Total));
        }
    }

    public long UnitCost
    {
        get => _unitCost;
        set
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(UnitCost), "Harga beli tidak boleh negatif.");
            _ = checked(_qty * value);
            if (!Set(ref _unitCost, value)) return;
            OnPropertyChanged(nameof(Total));
        }
    }

    public long Total => Qty * UnitCost;
}

public partial class PurchaseOrderDialog : Window
{
    private readonly PurchaseOrderRepository _orders;
    private readonly ProductRepository? _productRepository;
    private readonly IReadOnlyList<Product>? _products;
    private readonly PurchaseOrder? _existing;
    private readonly List<Supplier> _suppliers;

    public PurchaseOrderDialog(PurchaseOrder? existing, IReadOnlyList<Supplier> suppliers,
        PurchaseOrderRepository orders, ProductRepository products)
        : this(existing, suppliers, orders, products, null) { }

    public PurchaseOrderDialog(PurchaseOrder? existing, IReadOnlyList<Supplier> suppliers,
        IReadOnlyList<Product> products, PurchaseOrderRepository orders)
        : this(existing, suppliers, orders, null, products) { }

    private PurchaseOrderDialog(PurchaseOrder? existing, IReadOnlyList<Supplier> suppliers,
        PurchaseOrderRepository orders, ProductRepository? productRepository, IReadOnlyList<Product>? products)
    {
        InitializeComponent();
        _existing = existing;
        _suppliers = suppliers.ToList();
        _orders = orders;
        _productRepository = productRepository;
        _products = products;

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
                    UnitId=item.UnitId, UnitName=item.UnitName, UnitFactor=item.UnitFactor,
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
        => RefreshSearch();

    private void RefreshSearch()
    {
        if (_productRepository is null && _products is null) return;
        var query = (SearchBox.Text ?? "").Trim();
        var exact = query.Length > 0
            ? _productRepository?.GetByBarcode(query)
              ?? _products?.FirstOrDefault(p => p.Barcode.Equals(query, StringComparison.OrdinalIgnoreCase))
            : null;
        if (exact is { IsStockless: false })
        {
            ProductBox.ItemsSource = new List<Product> { exact }; ProductBox.SelectedIndex = 0; return;
        }
        var source = _productRepository is not null
            ? _productRepository.GetAll(query: query, limit: 20)
            : _products!;
        source = source.Where(p => !p.IsStockless).ToList();
        var list = query.Length == 0
            ? source.Take(20)
            : source.Where(p =>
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
            var units = new List<ProductUnit> { new() { ProductId=product.Id, Name=product.Unit, Factor=1, SellPrice=product.SellPrice } };
            units.AddRange(new ProductUnitRepository().GetAll(product.Id));
            UnitChoice.ItemsSource = units;
            UnitChoice.SelectedIndex = Math.Max(0, units.FindIndex(u => u.Id == (product.SaleUnit?.Id ?? 0)));
            QtyBox.Text = "1";
        }
        else { CostBox.Text = ""; QtyBox.Text = ""; }
    }

    private void Unit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProductBox.SelectedItem is Product p && UnitChoice.SelectedItem is ProductUnit u)
        {
            try { CostBox.Text = checked(p.CostPrice * u.Factor).ToString("N0"); }
            catch (OverflowException) { CostBox.Text = ""; ErrorText.Text = "Harga satuan terlalu besar."; }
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

        try
        {
            var unit = UnitChoice.SelectedItem as ProductUnit ?? throw new InvalidOperationException("Pilih satuan pembelian.");
            long? unitId = unit.Id==0 ? null : unit.Id;
            var line = Lines.FirstOrDefault(l => l.ProductId == product.Id && l.UnitId == unitId);
            if (line is not null)
            {
                if (line.UnitCost != cost)
                    throw new InvalidOperationException("Barang sudah ada dengan harga berbeda. Ubah harga pada baris yang ada terlebih dahulu.");
                line.Qty = checked(line.Qty + qty);
            }
            else
            {
                line = new PoDraftLine { UnitId=unitId, UnitName=unit.Name, UnitFactor=unit.Factor, ProductId = product.Id, Barcode = product.Barcode,
                    Name = product.Name, Qty = qty, UnitCost = cost };
                line.PropertyChanged += Line_PropertyChanged;
                Lines.Add(line);
            }
        }
        catch (Exception ex) when (ex is OverflowException or InvalidOperationException)
        {
            ErrorText.Text = ex is OverflowException ? "Jumlah atau total PO terlalu besar." : ex.Message;
            return;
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
    {
        try { TotalText.Text = Money.Format(Lines.Sum(l => l.Total)); }
        catch (OverflowException)
        {
            TotalText.Text = "Total terlalu besar";
            ErrorText.Text = "Kurangi qty atau harga; total PO melebihi batas nominal.";
        }
    }

    private static bool HasValidationErrors(DependencyObject node)
    {
        if (Validation.GetHasError(node)) return true;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            if (HasValidationErrors(System.Windows.Media.VisualTreeHelper.GetChild(node, i))) return true;
        return false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorText.Text = "";
            if (!ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true) ||
                !ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true) || HasValidationErrors(ItemsGrid))
                throw new InvalidOperationException("Perbaiki nilai qty atau harga yang tidak valid pada tabel sebelum menyimpan.");
            if (SupplierBox.SelectedItem is not Supplier supplier)
                throw new InvalidOperationException("Pilih pemasok terlebih dahulu.");
            if (Lines.Count == 0)
                throw new InvalidOperationException("Tambahkan minimal satu barang.");
            if (Lines.Any(l => l.Qty <= 0 || l.UnitCost <= 0))
                throw new InvalidOperationException("Qty dan harga beli harus lebih dari nol.");

            var po = new PurchaseOrder { Id = _existing?.Id ?? 0, Number = _existing?.Number ?? "", Status = "Draft" };
            po.SupplierId = supplier.Id;
            po.OrderDate = OrderDatePicker.SelectedDate ?? DateTime.Today;
            po.ExpectedDate = ExpectedDatePicker.SelectedDate;
            po.Note = NoteBox.Text.Trim();
            po.Items = Lines.Select(l => new PurchaseOrderItem
            {
                UnitId=l.UnitId, UnitName=l.UnitName, UnitFactor=l.UnitFactor,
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
            AppLog.Error("po.save", $"Gagal menyimpan PO {_existing?.Number}", ex);
            ErrorText.Text = ex.Message;
        }
    }
}
