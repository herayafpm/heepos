using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

internal static partial class LocalFeaturePages
{
    // ---------------- LOKASI STOK & PEMASOK ----------------
    internal static FormPanel StockNetworkPage(ViewModels.DialogService dialogs)
    {
        var page = new FormPanel("Lokasi Stok & Pemasok");
        page.Hint("Kelola gudang/toko, transfer stok antar lokasi, dan petakan produk ke pemasok untuk membandingkan harga beli. Toko Utama adalah lokasi default yang tersinkron dengan stok produk.");
        page.Action("Kelola Lokasi", () => ManageLocations(dialogs));
        page.Action("Transfer Stok", () => TransferStockDialog(dialogs));
        page.Action("Riwayat Transfer", () => ShowTransfers());
        page.Action("Pemasok per Produk", () => ManageSupplierProducts(dialogs));
        page.Action("Laporan Nilai & Selisih Lokasi", () => ShowLocationValuation());
        page.Action("Kelola Outlet & Outlet Aktif", () => ManageOutlets(dialogs));
        page.Action("Laporan per Outlet", () => ShowOutletReport());
        page.Action("Muat Ulang", () => { });
        return page;
    }

    private static void ManageOutlets(ViewModels.DialogService dialogs)
    {
        var repo = new OutletRepository();
        var d = new TradingDialog("Outlet / Toko", 780, 600) { Owner = Owner };
        d.Hint("Outlet aktif dipakai untuk menandai penjualan, shift kas, biaya, dan pembelian baru. Data lama otomatis masuk ke outlet pusat. Pada host multi-outlet, buat database terpisah per outlet agar host melayani banyak toko dengan data masing-masing.");
        var list = d.Field("Daftar outlet", new ListBox { Height = 280, DisplayMemberPath = "Label" });
        void Load()
        {
            list.ItemsSource = repo.GetAll(includeInactive: true);
            using var conn = Db.Open();
            var current = repo.GetById(OutletRepository.GetCurrentId(conn))?.Label ?? "-";
            d.Hint("Outlet aktif saat ini: " + current + ". Outlet aktif dipakai untuk atribusi transaksi baru dan laporan per outlet.");
        }
        void Edit(Outlet? existing)
        {
            var e = new TradingDialog(existing is null ? "Tambah Outlet" : "Ubah Outlet", 480, 520) { Owner = d };
            var code = e.Field("Kode outlet", new HintBox { Hint = "Contoh: CABANG2", Text = existing?.Code ?? "", MaxLength = 20 });
            var name = e.Field("Nama outlet", new HintBox { Hint = "Contoh: Toko Cabang 2", Text = existing?.Name ?? "", MaxLength = 80 });
            var address = e.Field("Alamat", new HintBox { Hint = "Opsional", Text = existing?.Address ?? "", MaxLength = 200 });
            var phone = e.Field("Telepon", new HintBox { Hint = "Opsional", Text = existing?.Phone ?? "", MaxLength = 40 });
            var active = e.Field("Status", new CheckBox { Content = "Aktif", IsChecked = existing?.Active ?? true });
            e.Action("Simpan", () =>
            {
                if (!RequireManager(dialogs)) return;
                repo.Save(new Outlet
                {
                    Id = existing?.Id ?? 0, Code = code.Text, Name = name.Text, Address = address.Text, Phone = phone.Text,
                    Active = active.IsChecked == true
                });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is Outlet o) Edit(o); });
        d.Action("Jadikan Outlet Aktif", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not Outlet o) throw new InvalidOperationException("Pilih outlet terlebih dahulu.");
            repo.SetCurrent(o.Id);
            Load();
        });
        d.Action("Buat Database Terpisah", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not Outlet o) throw new InvalidOperationException("Pilih outlet terlebih dahulu.");
            if (o.IsDefault) throw new InvalidOperationException("Outlet pusat memakai database utama host.");
            if (o.HasSeparateDatabase) throw new InvalidOperationException("Outlet ini sudah memiliki database terpisah: " + o.DbPath);
            if (AppMessageBox.Show(d, $"Buat database terpisah untuk outlet {o.Name} ({o.Code})?\nMaster produk, member, pemasok, voucher, dan gift card akan disalin sebagai data awal.", "Database Outlet", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var path = OutletDatabaseService.CreateOutletDatabase(o);
            Load();
            d.Hint("Database outlet dibuat: " + path);
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ShowOutletReport()
    {
        var from = DateTime.Today.AddDays(-30);
        var to = DateTime.Today;
        var report = new OutletReportService().GetReport(from, to);
        var lines = new List<string> { $"Laporan konsolidasi per outlet {from:dd/MM/yyyy} s/d {to:dd/MM/yyyy}", "" };
        foreach (var row in report.Rows) lines.Add(row.Label);
        if (report.Rows.Count == 0) lines.Add("Belum ada outlet aktif.");
        lines.Add("");
        lines.Add($"Total omzet: {Money.Format(report.NetSales)} | Total laba kotor: {Money.Format(report.Profit)} | Total biaya: {Money.Format(report.Expenses)} | Kas shift terbuka: {Money.Format(report.OpenShiftCash)}");
        if (report.HasErrors)
            lines.Add($"PERINGATAN: {report.ErrorCount} outlet gagal dibaca; periksa pesan GAGAL di atas.");
        var body = string.Join("\n", lines);
        new TextReportWindow("Laporan per Outlet", body, () => { }) { Owner = Owner }.ShowDialog();
    }

    private static void ShowLocationValuation()
    {
        var rows = new StockLocationRepository().GetValuationReport();
        var lines = new List<string>
        {
            "Nilai stok per lokasi/gudang dan rekonsiliasi selisih",
            "Selisih outlet utama = jumlah |stok lokasi utama - stok produk|; selisih lokasi lain = stok saat ini - transfer bersih.",
            ""
        };
        foreach (var row in rows)
            lines.Add(row.Label);
        var totalValue = rows.Sum(r => r.TotalValue);
        var totalVariance = rows.Sum(r => r.VarianceQty);
        lines.Add("");
        lines.Add($"Total nilai stok: {Money.Format(totalValue)} | Total selisih tercatat: {totalVariance:N0}");
        var body = string.Join("\n", lines);
        new TextReportWindow("Nilai & Selisih Stok per Lokasi", body, () => { }) { Owner = Owner }.ShowDialog();
    }

    private static void ManageLocations(ViewModels.DialogService dialogs)
    {
        var repo = new StockLocationRepository();
        var d = new TradingDialog("Lokasi Stok", 760, 560) { Owner = Owner };
        d.Hint("Lokasi utama tidak dapat dinonaktifkan. Transfer stok mengurangi stok asal dan menambah stok tujuan secara atomik.");
        var list = d.Field("Lokasi", new ListBox { Height = 260, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetLocations(includeInactive: true);
        void Edit(StockLocation? existing)
        {
            if (existing is { IsDefault: true }) throw new InvalidOperationException("Lokasi utama tidak dapat diubah.");
            var e = new TradingDialog(existing is null ? "Tambah Lokasi" : "Ubah Lokasi", 460, 460) { Owner = d };
            var code = e.Field("Kode lokasi", new HintBox { Hint = "Contoh: GUDANG", Text = existing?.Code ?? "", MaxLength = 20 });
            var name = e.Field("Nama lokasi", new HintBox { Hint = "Contoh: Gudang Belakang", Text = existing?.Name ?? "", MaxLength = 80 });
            var kind = e.Field("Jenis lokasi", new ComboBox
            {
                ItemsSource = new[] { "outlet", "gudang" },
                SelectedItem = existing?.Kind ?? "outlet"
            });
            var active = e.Field("Status", new CheckBox { Content = "Aktif", IsChecked = existing?.Active ?? true });
            e.Action("Simpan", () =>
            {
                if (!RequireManager(dialogs)) return;
                repo.SaveLocation(new StockLocation
                {
                    Id = existing?.Id ?? 0, Code = code.Text, Name = name.Text,
                    Kind = kind.SelectedItem as string ?? "outlet", Active = active.IsChecked == true
                });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is StockLocation l) Edit(l); });
        d.Action("Aktif / Nonaktif", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not StockLocation l) throw new InvalidOperationException("Pilih lokasi terlebih dahulu.");
            repo.SetActive(l.Id, !l.Active); Load();
        });
        d.Action("Lihat Stok", () =>
        {
            if (list.SelectedItem is not StockLocation l) throw new InvalidOperationException("Pilih lokasi terlebih dahulu.");
            var rows = repo.GetLocationInventory(l.Id).Select(p => $"{p.Barcode} | {p.ProductName} | {p.Stock:N0} {p.Unit}" + (p.IsLow ? " (menipis)" : ""));
            new TextReportWindow("Stok " + l.Name, string.Join("\n", rows.DefaultIfEmpty("Belum ada produk.")), () => { }) { Owner = d }.ShowDialog();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void TransferStockDialog(ViewModels.DialogService dialogs)
    {
        var repo = new StockLocationRepository();
        var locations = repo.GetLocations(includeInactive: false);
        if (locations.Count < 2)
            throw new InvalidOperationException("Tambahkan minimal satu lokasi lain terlebih dahulu melalui Kelola Lokasi.");
        var d = new TradingDialog("Transfer Stok", 620, 630) { Owner = Owner };
        d.Hint("Transfer tidak mengubah total nilai stok, hanya memindahkan kuantitas antar lokasi. Batch kedaluwarsa hanya dikelola untuk Toko Utama.");
        var products = d.Field("Produk", new ComboBox { DisplayMemberPath = "Name" });
        Placeholder.SetText(products, "Ketik nama atau barcode produk");
        ProductSearch.Attach(products, q => new ProductRepository().GetAll(query: q, limit: 100));
        var from = d.Field("Lokasi asal", new ComboBox { ItemsSource = locations, DisplayMemberPath = "Label", SelectedIndex = 0 });
        var to = d.Field("Lokasi tujuan", new ComboBox { ItemsSource = locations, DisplayMemberPath = "Label", SelectedIndex = 1 });
        var qty = d.Field("Jumlah (satuan dasar)", new HintBox { Hint = "Contoh: 5", Text = "1" });
        var note = d.Field("Catatan", new HintBox { Hint = "Contoh: kirim ke gudang", MaxLength = 500 });
        d.Action("Simpan Transfer", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (products.SelectedItem is not Product p || from.SelectedItem is not StockLocation f || to.SelectedItem is not StockLocation t)
                throw new InvalidOperationException("Pilih produk, lokasi asal, dan tujuan.");
            if (!Money.TryParse(qty.Text, out var n) || n <= 0) throw new InvalidOperationException("Jumlah transfer tidak valid.");
            var result = repo.Transfer(p.Id, f.Id, t.Id, n, note.Text);
            d.Hint("Transfer tersimpan: " + result.Label);
            products.Text = ""; qty.Text = "1";
        });
        d.Action("Tutup", () => d.Close());
        d.ShowDialog();
    }

    private static void ShowTransfers()
    {
        var rows = new StockLocationRepository().GetTransfers(300)
            .Select(t => $"{t.CreatedAt:dd/MM/yyyy HH:mm} | {t.Number} | {t.ProductName} {t.Qty:N0} {t.Unit} | {t.FromLocationName} → {t.ToLocationName} | {t.OperatorName} {t.Note}");
        new TextReportWindow("Riwayat Transfer Stok", string.Join("\n", rows.DefaultIfEmpty("Belum ada transfer stok.")), () => { }) { Owner = Owner }.ShowDialog();
    }

    private static void ManageSupplierProducts(ViewModels.DialogService dialogs)
    {
        var repo = new SupplierProductRepository();
        var suppliers = new SupplierRepository().GetAll();
        var d = new TradingDialog("Pemasok per Produk & Harga", 960, 680) { Owner = Owner };
        d.Hint("Bandingkan harga beli per satuan dasar. Harga dari penerimaan PO otomatis memperbarui harga terakhir pemasok. Tanda utama dipakai sebagai rekomendasi pemasok.");
        var products = d.Field("Produk", new ComboBox { DisplayMemberPath = "Name" });
        Placeholder.SetText(products, "Ketik nama atau barcode produk");
        ProductSearch.Attach(products, q => new ProductRepository().GetAll(query: q, limit: 100));
        var list = d.Field("Pemasok produk ini", new ListBox { Height = 260, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = products.SelectedItem is Product p ? repo.GetForProduct(p.Id) : null;
        products.SelectionChanged += (_, _) => Load();
        d.Action("Tambah / Ubah", () =>
        {
            if (products.SelectedItem is not Product p) throw new InvalidOperationException("Pilih produk terlebih dahulu.");
            if (suppliers.Count == 0) throw new InvalidOperationException("Belum ada pemasok.");
            var existing = list.SelectedItem as SupplierProduct;
            var e = new TradingDialog("Pemasok Produk", 520, 590) { Owner = d };
            var supplier = e.Field("Pemasok", new ComboBox { ItemsSource = suppliers, DisplayMemberPath = "DisplayName", SelectedItem = existing is null ? null : suppliers.FirstOrDefault(s => s.Id == existing.SupplierId) });
            var sku = e.Field("Kode/SKU pemasok", new HintBox { Hint = "Opsional", Text = existing?.SupplierSku ?? "", MaxLength = 80 });
            var cost = e.Field("Harga beli per satuan dasar (Rp)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 3500", Text = (existing?.EffectiveCost ?? 0).ToString() }));
            var lead = e.Field("Lead time (hari)", new HintBox { Hint = "Contoh: 2", Text = (existing?.LeadDays ?? 0).ToString() });
            var preferred = e.Field("Pemasok utama", new CheckBox { Content = "Jadikan pemasok utama produk ini", IsChecked = existing?.Preferred ?? false });
            var note = e.Field("Catatan", new HintBox { Hint = "Opsional", Text = existing?.Note ?? "", MaxLength = 300 });
            e.Action("Simpan", () =>
            {
                if (!RequireManager(dialogs)) return;
                if (supplier.SelectedItem is not Supplier s || !Money.TryParse(cost.Text, out var c) || !int.TryParse(lead.Text, out var l))
                    throw new InvalidOperationException("Pilih pemasok dan isi harga/lead time yang valid.");
                repo.Save(p.Id, s.Id, sku.Text, c, l, preferred.IsChecked == true, note.Text);
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        });
        d.Action("Hapus", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not SupplierProduct sp) throw new InvalidOperationException("Pilih pemasok produk terlebih dahulu.");
            repo.Remove(sp.ProductId, sp.SupplierId); Load();
        });
        d.Action("Muat Ulang", Load);
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }
}
