using HeePOS.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

internal static class OperationsDialogs
{
    private static DataGrid Grid(bool editable = false)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false,
            CanUserDeleteRows = false, Height = 270, SelectionMode = DataGridSelectionMode.Single };
        grid.SetResourceReference(FrameworkElement.StyleProperty, "AppDataGrid");
        grid.IsReadOnly = !editable;
        return grid;
    }

    private static void Column(DataGrid grid, string header, string path, double width, string? format = null)
        => grid.Columns.Add(new DataGridTextColumn { Header = header, IsReadOnly = true, Width = width,
            Binding = new Binding(path) { StringFormat = format } });

    internal static void Expenses(Window owner, DialogService dialogs, DateTime initialFrom, DateTime initialTo)
    {
        OperatorSession.RequireManager();
        var repo = new ExpenseRepository();
        var d = new TradingDialog("Riwayat / batalkan biaya", 1050, 730) { Owner = owner };
        d.Hint("Periode menyaring tanggal pencatatan biaya. Pembatalan hanya sekali dan tetap menyimpan catatan asli. Tunai dikembalikan ke shift yang sedang terbuka; shift lama tidak diubah.");
        var from = d.Field("Dari", new DatePicker { SelectedDate = initialFrom });
        var to = d.Field("Sampai", new DatePicker { SelectedDate = initialTo });
        var all = d.Field("Status", new CheckBox { Content = "Sertakan biaya dibatalkan", IsChecked = true });
        var grid = Grid(); d.Body.Children.Add(grid);
        Column(grid, "ID", "Id", 65); Column(grid, "Waktu", "CreatedAt", 155, "dd/MM/yyyy HH:mm:ss");
        Column(grid, "Kategori", "Category", 140); Column(grid, "Nominal", "AmountLabel", 135);
        Column(grid, "Metode", "Method", 100); Column(grid, "Status", "StatusLabel", 105);
        Column(grid, "Keterangan", "Note", 260);
        var page = new TextBlock { Margin = new Thickness(0, 10, 0, 0) }; d.Body.Children.Add(page);
        int index = 0; bool more = false;
        void Load()
        {
            if (from.SelectedDate is null || to.SelectedDate is null) throw new InvalidOperationException("Pilih periode.");
            var rows = repo.GetAll(from.SelectedDate.Value, to.SelectedDate.Value, all.IsChecked == true, index * 100);
            more = rows.Count > 100; grid.ItemsSource = rows.Take(100).ToList();
            page.Text = $"Halaman {index + 1} · {Math.Min(100, rows.Count)} catatan";
        }
        d.Action("Muat ulang", () => { index = 0; Load(); });
        d.Action("Sebelumnya", () => { if (index > 0) { index--; Load(); } });
        d.Action("Berikutnya", () => { if (more) { index++; Load(); } });
        d.Action("Rincian / Batalkan", () =>
        {
            if (grid.SelectedItem is not OperatingExpense row) throw new InvalidOperationException("Pilih biaya terlebih dahulu.");
            var e = new TradingDialog($"Biaya #{row.Id}", 620, 650) { Owner = d };
            e.Hint($"{row.CreatedAt:dd/MM/yyyy HH:mm:ss} · {row.Category}\n{row.AmountLabel} · {row.Method}\nReferensi: {row.Reference}\nKeterangan: {row.Note}");
            if (row.IsCancelled)
                e.Hint($"Dibatalkan {row.CancelledAt:dd/MM/yyyy HH:mm:ss} oleh {row.CancelledBy}\nAlasan: {row.CancellationReason}\nReferensi: {row.CancellationReference}");
            else
            {
                e.Hint(row.Method == "Tunai"
                    ? "Pastikan nominal kembali tersedia secara fisik di drawer. Pembatalan menambah kas shift aktif sebesar nominal asli."
                    : "Pembatalan hanya mencatat koreksi; aplikasi tidak mengirim atau menarik dana bank. Pastikan dana sudah kembali atau ini koreksi pencatatan yang salah.");
                var reason = e.Field("Alasan pembatalan", new HintBox { Hint = "Tulis alasan pembatalan biaya", MaxLength = 1000, AcceptsReturn = true, Height = 85, TextWrapping = TextWrapping.Wrap });
                var reference = e.Field("Referensi pengembalian / koreksi (wajib untuk transfer)", new HintBox { Hint = "Nomor bukti pengembalian transfer / catatan koreksi", MaxLength = 200 });
                var confirmed = e.Field("Konfirmasi", new CheckBox { Content = "Nominal sudah kembali / pencatatan memang perlu dikoreksi" });
                e.Action("Batalkan biaya", () =>
                {
                    if (string.IsNullOrWhiteSpace(reason.Text)) throw new InvalidOperationException("Isi alasan pembatalan.");
                    if (row.Method == "Transfer" && string.IsNullOrWhiteSpace(reference.Text))
                        throw new InvalidOperationException("Isi referensi pengembalian transfer atau koreksi pencatatan.");
                    if (confirmed.IsChecked != true) throw new InvalidOperationException("Konfirmasikan pengembalian atau koreksi terlebih dahulu.");
                    if (!dialogs.RequireManager()) return;
                    if (AppMessageBox.Show(e, $"Batalkan biaya #{row.Id} sebesar {row.AmountLabel}?", "Pembatalan biaya",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    repo.Cancel(row.Id, reason.Text, reference.Text); e.DialogResult = true;
                });
            }
            e.Action("Tutup", () => e.Close());
            if (e.ShowDialog() == true) Load();
        });
        d.Action("Tutup", () => d.Close()); Load(); d.ShowDialog();
    }

    private sealed record BatchChoice(ProductBatch Batch)
    {
        public override string ToString() => $"Batch #{Batch.Id} · kedaluwarsa {Batch.ExpiryLabel} · sisa {Batch.QtyRemaining:N0}";
    }

    internal static bool RecordLoss(Window owner, DialogService dialogs, Product product)
    {
        OperatorSession.RequireManager();
        var fresh = new ProductRepository().GetById(product.Id)
            ?? throw new InvalidOperationException("Produk tidak ditemukan.");
        if (fresh.Stock <= 0) throw new InvalidOperationException("Produk tidak memiliki stok untuk dicatat sebagai kerugian.");
        var d = new TradingDialog("Catat barang rusak / hilang / kedaluwarsa", 680, 690) { Owner = owner };
        d.Hint($"{fresh.Name} · stok {fresh.Stock:N0} {fresh.Unit}\nPilih batch asal sesuai barang fisik. Pencatatan langsung mengurangi stok, tanpa mutasi kas. Jangan koreksi stok yang sama lagi melalui menu lain.");
        var choices = new ProductRepository().GetBatches(fresh.Id).Select(b => new BatchChoice(b)).ToList();
        if (choices.Count == 0) throw new InvalidOperationException("Tidak ada batch tersedia untuk produk ini. Periksa data stok.");
        var batch = d.Field("Batch asal", new ComboBox { ItemsSource = choices, SelectedIndex = choices.Count > 0 ? 0 : -1 });
        var kind = d.Field("Jenis kerugian", new ComboBox { ItemsSource = new[] { "Rusak", "Hilang", "Kedaluwarsa" }, SelectedIndex = 0 });
        var qty = d.Field($"Jumlah dalam satuan dasar ({fresh.Unit})", new HintBox { Hint = "Jumlah barang yang hilang atau rusak", Text = "1" });
        var valuation = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
        d.Body.Children.Add(valuation);
        void Update()
        {
            valuation.Text = Money.TryParse(qty.Text, out var n) && n > 0 && fresh.CostPrice >= 0 &&
                (fresh.CostPrice == 0 || n <= long.MaxValue / fresh.CostPrice)
                ? $"Nilai kerugian: {Money.Format(n * fresh.CostPrice)} ({Money.Format(fresh.CostPrice)} per {fresh.Unit}, harga beli rata-rata saat ini)."
                : "Isi jumlah bulat positif yang valid.";
        }
        qty.TextChanged += (_, _) => Update(); Update();
        var reason = d.Field("Alasan / rincian kejadian", new HintBox { Hint = "Jelaskan kejadiannya, mis. pecah saat bongkar muat", MaxLength = 1000, AcceptsReturn = true, Height = 85, TextWrapping = TextWrapping.Wrap });
        d.Hint("Tanggal batch yang belum diketahui perlu diperiksa dari barang fisik. Catatan kerugian disimpan permanen bersama nama barang, satuan, nilai dan identitas pemilik.");
        d.Action("Batal", () => d.DialogResult = false);
        d.Action("Catat kerugian", () =>
        {
            if (batch.SelectedItem is not BatchChoice choice || kind.SelectedItem is not string k ||
                !Money.TryParse(qty.Text, out var count) || count <= 0 || count > choice.Batch.QtyRemaining || count > fresh.Stock)
                throw new InvalidOperationException("Pilih batch dan isi jumlah positif yang tidak melebihi stok/batch.");
            if (string.IsNullOrWhiteSpace(reason.Text)) throw new InvalidOperationException("Isi alasan kerugian.");
            var total = checked(count * fresh.CostPrice);
            if (!dialogs.RequireManager()) return;
            if (AppMessageBox.Show(d, $"Catat {k.ToLowerInvariant()} {count:N0} {fresh.Unit} dari batch #{choice.Batch.Id}?\nNilai kerugian {Money.Format(total)}.",
                    "Kerugian stok", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            new StockLossRepository().Record(fresh, choice.Batch, count, k, reason.Text); d.DialogResult = true;
        });
        return d.ShowDialog() == true;
    }

    internal static void LossHistory(Window owner, DialogService dialogs, DateTime initialFrom, DateTime initialTo)
    {
        OperatorSession.RequireManager();
        var repo = new StockLossRepository();
        var d = new TradingDialog("Riwayat kerugian stok", 1080, 700) { Owner = owner };
        var from = d.Field("Dari", new DatePicker { SelectedDate = initialFrom });
        var to = d.Field("Sampai", new DatePicker { SelectedDate = initialTo });
        d.Hint("Nilai memakai harga beli rata-rata saat pencatatan. Laporan/cetak mencakup seluruh catatan dalam periode, bukan hanya halaman ini.");
        var grid = Grid(); d.Body.Children.Add(grid);
        Column(grid, "ID", "Id", 65); Column(grid, "Waktu", "CreatedAt", 155, "dd/MM/yyyy HH:mm:ss");
        Column(grid, "Produk", "ProductName", 190); Column(grid, "Batch", "BatchId", 75);
        Column(grid, "Jenis", "Kind", 115); Column(grid, "Jumlah", "Qty", 80, "N0");
        Column(grid, "Satuan", "Unit", 80); Column(grid, "Kerugian", "TotalLabel", 135);
        Column(grid, "Alasan", "Reason", 260); Column(grid, "Operator", "OperatorName", 150);
        var page = new TextBlock { Margin = new Thickness(0, 10, 0, 0) }; d.Body.Children.Add(page);
        int index = 0; bool more = false;
        void Load()
        {
            if (from.SelectedDate is null || to.SelectedDate is null) throw new InvalidOperationException("Pilih periode.");
            var rows = repo.GetAll(from.SelectedDate.Value, to.SelectedDate.Value, index * 100);
            more = rows.Count > 100; grid.ItemsSource = rows.Take(100).ToList();
            page.Text = $"Halaman {index + 1} · {Math.Min(100, rows.Count)} catatan";
        }
        d.Action("Muat ulang", () => { index = 0; Load(); });
        d.Action("Sebelumnya", () => { if (index > 0) { index--; Load(); } });
        d.Action("Berikutnya", () => { if (more) { index++; Load(); } });
        d.Action("Laporan / cetak", () =>
        {
            if (from.SelectedDate is null || to.SelectedDate is null) throw new InvalidOperationException("Pilih periode.");
            var f = from.SelectedDate.Value; var t = to.SelectedDate.Value;
            var text = BackgroundOperationWindow.Run(d, "Memuat kerugian stok", (_, cancellation) => repo.LoadReport(f, t, cancellation));
            new TextReportWindow("Kerugian stok", text, () => dialogs.PrintReport("Kerugian stok", text)) { Owner = d }.ShowDialog();
        });
        d.Action("Tutup", () => d.Close()); Load(); d.ShowDialog();
    }

    private sealed class ReorderRow
    {
        public ReorderSuggestion Snapshot { get; }
        public bool Selected { get; set; }
        public string QtyText { get; set; }
        public string CostLabel => Money.Format(Snapshot.UnitCost);
        public ReorderRow(ReorderSuggestion snapshot) { Snapshot = snapshot; QtyText = snapshot.SuggestedQty.ToString(); }
    }

    internal static PurchaseOrder? Reorder(Window owner, DialogService dialogs)
    {
        OperatorSession.RequireManager();
        var repo = new ReorderRepository();
        var d = new TradingDialog("Saran belanja ulang", 1140, 810) { Owner = owner };
        d.Hint("Produk aktif dengan stok ≤ minimum. Target = minimum × pengali (minimum nol memakai target 1). Saran = target − stok − sisa PO, paling kecil nol. PO draf, dipesan dan diterima sebagian dari semua pemasok turut dihitung.");
        var search = d.Field("Cari nama / barcode", new HintBox { Hint = "Ketik nama atau barcode produk", MaxLength = 100 });
        var multiplier = d.Field("Pengali target stok minimum (1–10)", new HintBox { Hint = "Contoh: 2", Text = "2", MaxLength = 2 });
        var supplier = d.Field("Pemasok untuk draf PO", new ComboBox { ItemsSource = new SupplierRepository().GetAll(), DisplayMemberPath = "Name" });
        ComboBoxClear.SetIsEnabled(supplier, true);
        var note = d.Field("Catatan PO (opsional)", new HintBox { Hint = "Catatan untuk pemasok (opsional)", MaxLength = 1000 });
        d.Hint("Centang produk dan ubah kolom Jumlah beli bila perlu. Jumlah/harga memakai satuan dasar. Pilihan berlaku untuk halaman ini; muat ulang atau pindah halaman menghapus pilihan. Harga usulan memakai harga beli rata-rata, sesuaikan di draf PO bila berbeda dari harga pemasok.");
        var grid = Grid(editable: true); d.Body.Children.Add(grid);
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Pilih", Width = 65,
            Binding = new Binding("Selected") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
        Column(grid, "Produk", "Snapshot.Name", 180); Column(grid, "Barcode", "Snapshot.Barcode", 140);
        Column(grid, "Satuan", "Snapshot.Unit", 75); Column(grid, "Stok", "Snapshot.Stock", 75, "N0");
        Column(grid, "Minimum", "Snapshot.MinStock", 85, "N0"); Column(grid, "Sisa PO", "Snapshot.Incoming", 85, "N0");
        Column(grid, "Target", "Snapshot.Target", 85, "N0"); Column(grid, "Saran", "Snapshot.SuggestedQty", 85, "N0");
        grid.Columns.Add(new DataGridTextColumn { Header = "Jumlah beli", Width = 115,
            Binding = new Binding("QtyText") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
        Column(grid, "Harga / satuan", "CostLabel", 135);
        var page = new TextBlock { Margin = new Thickness(0, 10, 0, 0) }; d.Body.Children.Add(page);
        int index = 0; bool more = false;
        int loadedMultiplier = 2; string loadedQuery = ""; List<ReorderRow> rows = new(); PurchaseOrder? created = null;
        void Load()
        {
            if (!int.TryParse(multiplier.Text, out var m) || m is < 1 or > 10)
                throw new InvalidOperationException("Pengali target harus 1–10.");
            var suggestions = repo.GetAll(search.Text, m, index * 100);
            loadedMultiplier = m; loadedQuery = search.Text;
            more = suggestions.Count > 100; rows = suggestions.Take(100).Select(s => new ReorderRow(s)).ToList();
            grid.ItemsSource = rows; page.Text = $"Halaman {index + 1} · {rows.Count} produk · centang produk untuk membuat draf";
        }
        void Commit()
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
                throw new InvalidOperationException("Selesaikan perubahan jumlah terlebih dahulu.");
        }
        void CheckFilters()
        {
            if (!int.TryParse(multiplier.Text, out var m) || m != loadedMultiplier || search.Text != loadedQuery)
                throw new InvalidOperationException("Filter/target berubah. Klik Muat ulang dahulu.");
        }
        d.Action("Muat ulang", () => { index = 0; Load(); });
        d.Action("Sebelumnya", () => { CheckFilters(); if (index > 0) { index--; Load(); } });
        d.Action("Berikutnya", () => { CheckFilters(); if (more) { index++; Load(); } });
        d.Action("Pilih halaman", () => { Commit(); foreach (var r in rows) r.Selected = r.Snapshot.SuggestedQty > 0; grid.Items.Refresh(); });
        d.Action("Buat draf PO", () =>
        {
            Commit(); CheckFilters();
            if (supplier.SelectedItem is not Supplier s) throw new InvalidOperationException("Pilih pemasok aktif terlebih dahulu.");
            var requests = new List<ReorderRequest>();
            foreach (var row in rows.Where(r => r.Selected))
            {
                if (!Money.TryParse(row.QtyText, out var qty) || qty <= 0)
                    throw new InvalidOperationException($"Jumlah beli {row.Snapshot.Name} harus bilangan bulat positif.");
                requests.Add(new(row.Snapshot, qty));
            }
            if (requests.Count == 0) throw new InvalidOperationException("Centang minimal satu produk.");
            var total = requests.Sum(r => checked(r.Qty * r.Snapshot.UnitCost));
            if (!dialogs.RequireManager()) return;
            if (AppMessageBox.Show(d, $"Buat draf PO untuk {s.Name}?\n{requests.Count} produk, perkiraan nilai {Money.Format(total)}.\nStok dan utang belum berubah. Periksa harga dan jumlah di draf sebelum dipesan.",
                    "Draf belanja ulang", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            created = repo.CreateDraft(s.Id, requests, loadedMultiplier, note.Text); d.DialogResult = true;
        });
        d.Action("Tutup", () => d.Close()); Load();
        return d.ShowDialog() == true ? created : null;
    }
}
