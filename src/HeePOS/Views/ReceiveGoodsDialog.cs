using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

/// <summary>Satu baris barang datang pada daftar terima barang.</summary>
internal sealed class ReceiveRow : ObservableObject
{
    private long _packs = 1;
    private long _packCost;

    public required long ProductId { get; init; }
    public long? UnitId { get; init; }
    public required long Factor { get; init; }
    public required string Name { get; init; }
    public required string UnitName { get; init; }
    public required string BaseUnit { get; init; }
    public DateTime? Expiry { get; init; }

    public long Packs
    {
        get => _packs;
        set => SetPacks(value);
    }
    public long PackCost
    {
        get => _packCost;
        set { _packCost = Math.Max(0, value); Changed(); }
    }
    public string PacksText
    {
        get => Money.FormatShort(_packs);
        set { if (Money.TryParse(value, out var v)) SetPacks(v); else Changed(); }
    }
    public string PackCostText
    {
        get => Money.FormatShort(_packCost);
        set { if (Money.TryParse(value, out var v)) PackCost = v; else Changed(); }
    }
    public string Total => $"{Money.FormatShort(_packs * Factor)} {BaseUnit}";
    public string ExpiryText => Expiry?.ToString("dd/MM/yyyy") ?? "-";

    private void SetPacks(long value)
    {
        if (value is > 0 and <= 1_000_000) _packs = value;
        Changed();
    }

    private void Changed()
    {
        foreach (var name in new[] { nameof(PacksText), nameof(PackCostText), nameof(Total) }) OnPropertyChanged(name);
    }
}

/// <summary>Penerimaan barang gudang: scan kemasan (pack/dus) lalu stok bertambah sesuai isinya.</summary>
internal static class ReceiveGoodsDialog
{
    /// <returns>Jumlah baris yang disimpan; 0 bila dibatalkan.</returns>
    public static int Show(ProductRepository products, DialogService dialogs)
    {
        var rows = new ObservableCollection<ReceiveRow>();
        var saved = 0;
        var dialog = new TradingDialog("Terima Barang (Scan)", 900, 680) { Owner = AppWindows.Owner };
        dialog.Hint("Scan barcode kemasan (pack/dus) atau barang satuan. Barcode kemasan didaftarkan di Produk → Satuan. " +
                    "Jumlah dan harga beli bisa diubah langsung di tabel.");
        var supplier = dialog.Field("Pemasok (opsional)", new HintBox { Hint = "Nama pemasok", MaxLength = 100 });
        var expiry = dialog.Field("Kedaluwarsa untuk scan berikutnya (opsional)", new DatePicker());
        var scan = dialog.Field("Scan barcode", new HintBox { Hint = "Scan atau ketik barcode, lalu Enter", MaxLength = 100 });
        var info = new TextBlock { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
        dialog.Body.Children.Add(info);

        var grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            SelectionMode = DataGridSelectionMode.Single, Height = 250,
        };
        if (dialog.TryFindResource("AppDataGrid") is Style style) grid.Style = style;
        grid.IsReadOnly = false;
        DataGridTextColumn Column(string header, string path, double width, bool editable = false) => new()
        {
            Header = header, IsReadOnly = !editable,
            Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
            Binding = new Binding(path) { Mode = editable ? BindingMode.TwoWay : BindingMode.OneWay },
        };
        grid.Columns.Add(Column("Barang", nameof(ReceiveRow.Name), 0));
        grid.Columns.Add(Column("Satuan", nameof(ReceiveRow.UnitName), 100));
        grid.Columns.Add(Column("Jumlah ✎", nameof(ReceiveRow.PacksText), 90, true));
        grid.Columns.Add(Column("Harga beli/satuan ✎", nameof(ReceiveRow.PackCostText), 160, true));
        grid.Columns.Add(Column("Masuk stok", nameof(ReceiveRow.Total), 120));
        grid.Columns.Add(Column("Kedaluwarsa", nameof(ReceiveRow.ExpiryText), 110));
        dialog.Body.Children.Add(grid);

        void Add()
        {
            var code = scan.Text.Trim();
            scan.Text = "";
            if (code.Length == 0) return;
            var product = products.GetByBarcode(code);
            if (product is null) { info.Text = $"Barcode {code} belum terdaftar. Daftarkan di halaman Produk."; return; }
            if (product.IsStockless) { info.Text = $"{product.Name} tidak memakai stok."; return; }

            var unit = product.SaleUnit;
            var date = expiry.SelectedDate;
            var row = rows.FirstOrDefault(r => r.ProductId == product.Id && r.UnitId == unit?.Id && r.Expiry == date);
            if (row is null)
            {
                row = new ReceiveRow
                {
                    ProductId = product.Id, UnitId = unit?.Id, Factor = unit?.Factor ?? 1, Name = product.Name,
                    UnitName = unit?.Name ?? product.Unit, BaseUnit = product.Unit, Expiry = date,
                    PackCost = checked(product.CostPrice * (unit?.Factor ?? 1)),
                };
                rows.Add(row);
            }
            else row.Packs++;
            grid.SelectedItem = row;
            grid.ScrollIntoView(row);
            info.Text = $"{row.Name}: {row.PacksText} {row.UnitName} = {row.Total}";
        }

        scan.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            try { grid.CommitEdit(DataGridEditingUnit.Row, true); Add(); }
            catch (Exception ex) { info.Text = ex.Message; }
        };

        dialog.Action("Tutup", () =>
        {
            if (rows.Count == 0 || dialogs.Confirm("Daftar barang belum disimpan. Buang daftar ini?", "Terima Barang"))
            {
                rows.Clear();
                dialog.Close();
            }
        });
        dialog.Action("Hapus baris", () =>
        {
            if (grid.SelectedItem is ReceiveRow row) rows.Remove(row);
            scan.Focus();
        });
        dialog.Action("Simpan penerimaan", () =>
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            products.ReceiveGoods(rows.Select(r => new GoodsReceiptLine(
                r.ProductId, r.UnitId, r.Factor, r.Packs, r.PackCost, r.Expiry)).ToList(), supplier.Text.Trim());
            saved = rows.Count;
            rows.Clear();
            dialog.DialogResult = true;
        });
        // Tombol X jendela juga tidak boleh membuang daftar tanpa konfirmasi.
        dialog.Closing += (_, e) =>
        {
            if (rows.Count > 0 && !dialogs.Confirm("Daftar barang belum disimpan. Buang daftar ini?", "Terima Barang"))
                e.Cancel = true;
        };
        dialog.Loaded += (_, _) => scan.Focus();
        dialog.ShowDialog();
        return saved;
    }
}
