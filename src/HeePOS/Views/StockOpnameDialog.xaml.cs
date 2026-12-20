using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public sealed class OpnameRow : ObservableObject
{
    private long? _physicalStock;
    public OpnameRow(Product product, StockOpnameItem? saved = null)
    {
        Product = product;
        SystemStock = saved?.SystemStock ?? product.Stock;
        _physicalStock = saved?.PhysicalStock;
    }
    public Product Product { get; }
    public string Barcode => Product.Barcode;
    public string Name => Product.Name;
    public long SystemStock { get; }
    public long? PhysicalStock
    {
        get => _physicalStock;
        set
        {
            if (value < 0) throw new ArgumentException("Stok fisik tidak boleh negatif.");
            if (Set(ref _physicalStock, value)) OnPropertyChanged(nameof(Difference));
        }
    }
    public long? Difference => PhysicalStock - SystemStock;
}
public partial class StockOpnameDialog : Window
{
    private const int InitialProductPage = 250;
    private const int SearchLimit = 200;

    private readonly StockOpnameRepository _opnames;
    private readonly DialogService _dialogs;
    private readonly ICollectionView _view;
    private readonly StockOpname _draft;
    private readonly ProductRepository? _productRepository;
    private readonly bool _includeInactive;
    private readonly HashSet<long> _rowIds = new();
    private readonly DispatcherTimer? _searchDebounce;
    private bool _dirty;
    private bool _saved;

    public StockOpnameDialog(IEnumerable<Product> products, StockOpnameRepository opnames,
        DialogService dialogs, StockOpname? draft = null)
        : this(opnames, dialogs, draft, null, products) { }

    public StockOpnameDialog(ProductRepository products, StockOpnameRepository opnames,
        DialogService dialogs, StockOpname? draft = null)
        : this(opnames, dialogs, draft, products,
            products.GetAll(includeInactive: false, limit: InitialProductPage)) { }

    private StockOpnameDialog(StockOpnameRepository opnames, DialogService dialogs, StockOpname? draft,
        ProductRepository? productRepository, IEnumerable<Product> initialProducts)
    {
        InitializeComponent();
        _opnames = opnames; _dialogs = dialogs;
        _draft = draft ?? new StockOpname();
        _productRepository = productRepository;
        _includeInactive = draft is not null;
        var savedRows = _draft.Items.ToDictionary(i => i.ProductId);
        Rows = new ObservableCollection<OpnameRow>();
        foreach (var product in initialProducts) AddRow(product, savedRows.GetValueOrDefault(product.Id));
        if (_productRepository is not null)
            foreach (var item in _draft.Items)
                if (!_rowIds.Contains(item.ProductId) && _productRepository.GetById(item.ProductId) is { } product)
                    AddRow(product, savedRows.GetValueOrDefault(product.Id));
        _view = CollectionViewSource.GetDefaultView(Rows);
        _view.Filter = FilterRow;
        RowsGrid.ItemsSource = _view;
        DataContext = this;
        NoteBox.Text = _draft.Note;
        NoteBox.TextChanged += (_, _) => _dirty = true;
        RowsGrid.CellEditEnding += (_, _) => _dirty = true;
        if (_productRepository is not null)
        {
            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); LoadSearchMatches(); _view.Refresh(); };
        }
        UpdateSummary();
        Loaded += (_, _) => SearchBox.Focus();
        Closing += (_, e) =>
        {
            if (_dirty && AppMessageBox.Show("Perubahan belum disimpan. Tutup dan abaikan perubahan?", "Stok Opname",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { e.Cancel = true; return; }
        };
    }

    public ObservableCollection<OpnameRow> Rows { get; }
    public bool Completed { get; private set; }
    public bool DraftSaved => _saved;

    private void AddRow(Product product, StockOpnameItem? saved)
    {
        if (product.IsStockless || !_rowIds.Add(product.Id)) return;
        var row = new OpnameRow(product, saved);
        row.PropertyChanged += Row_PropertyChanged;
        Rows.Add(row);
    }

    private bool FilterRow(object item) => item is OpnameRow row &&
        (SearchBox.Text.Trim().Length == 0 || row.Name.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
         row.Barcode.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase));

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_searchDebounce is not null)
        {
            _searchDebounce.Stop(); _searchDebounce.Start();
            return;
        }
        _view?.Refresh();
    }

    private void LoadSearchMatches()
    {
        if (_productRepository is null) return;
        var query = SearchBox.Text.Trim();
        if (query.Length == 0) return;
        foreach (var product in _productRepository.GetAll(includeInactive: _includeInactive, query: query, limit: SearchLimit))
            AddRow(product, null);
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OpnameRow.Difference)) return;
        _dirty = true; UpdateSummary();
    }
    private void UpdateSummary() => SummaryText.Text =
        $"{Rows.Count(r => r.PhysicalStock.HasValue):N0} dihitung · selisih {Rows.Sum(r => r.Difference ?? 0):+#,0;-#,0;0}";

    private bool PersistDraft()
    {
        if (!RowsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true) ||
            !RowsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true))
            throw new InvalidOperationException("Periksa nilai stok fisik sebelum menyimpan.");
        var items = Rows.Where(r => r.PhysicalStock.HasValue).Select(r => new StockOpnameItem
        {
            ProductId = r.Product.Id, SystemStock = r.SystemStock, PhysicalStock = r.PhysicalStock!.Value
        }).ToList();
        if (items.Count == 0) throw new InvalidOperationException("Isi stok fisik minimal satu barang. Kosong berarti belum dihitung.");
        if (!_dialogs.RequireManager()) return false;
        _draft.Items = items; _draft.Note = NoteBox.Text.Trim();
        _opnames.SaveDraft(_draft);
        _saved = true; _dirty = false;
        Title = $"Stok Opname · {_draft.Number}";
        return true;
    }

    private void Draft_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (PersistDraft()) ErrorText.Text = "Draf tersimpan. Stok belum disesuaikan; dapat dilanjutkan setelah aplikasi dibuka ulang.";
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private void Recount_Click(object sender, RoutedEventArgs e)
    {
        if (AppMessageBox.Show("Muat stok terbaru dan kosongkan SEMUA hasil hitung di dialog ini? Hitung fisik kembali setelahnya.",
            "Hitung Ulang", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var products = new ProductRepository();
            var fresh = Rows.Select(r => products.GetById(r.Product.Id)
                ?? throw new InvalidOperationException($"Produk {r.Name} tidak ditemukan.")).ToList();
            Rows.Clear();
            foreach (var product in fresh)
            {
                var row = new OpnameRow(product); row.PropertyChanged += Row_PropertyChanged; Rows.Add(row);
            }
            _dirty = true; UpdateSummary();
            ErrorText.Text = "Stok dimuat ulang. Isi kembali hasil hitung fisik lalu simpan draf.";
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AppMessageBox.Show("Selesaikan opname dan sesuaikan stok untuk semua barang yang sudah diisi? Barang kosong dilewati.",
                "Stok Opname", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!PersistDraft()) return;
            _opnames.CompleteDraft(_draft.Id, _draft.Revision);
            Completed = true; DialogResult = true;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }
}
