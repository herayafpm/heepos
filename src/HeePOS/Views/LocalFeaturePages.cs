using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

/// <summary>Halaman operasional lokal (voucher/gift card/tier, lokasi stok, kedaluwarsa, data, sinkronisasi LAN).</summary>
internal static class LocalFeaturePages
{
    private static Window Owner => AppWindows.Owner!;

    // ---------------- PROMO, GIFT CARD, TIER ----------------
    internal static FormPanel PromoPage()
    {
        var page = new FormPanel("Promo & Member");
        page.Hint("Voucher kode, gift card prabayar, dan tier member dihitung lokal saat checkout. Voucher/gift card dapat dipakai bersama kasir; tier memberi diskon otomatis sesuai total belanja member.");
        page.Action("Kelola Voucher", () => ManageVouchers());
        page.Action("Kelola Gift Card", () => ManageGiftCards());
        page.Action("Kelola Tier Member", () => ManageTiers());
        page.Action("Kelola Bundle / Buy X Get Y", () => ManageBundlePromos());
        page.Action("Muat Ulang", () => { });
        return page;
    }

    private static void ManageBundlePromos()
    {
        var repo = new BundlePromoRepository();
        var products = new ProductRepository();
        var d = new TradingDialog("Bundle & Buy X Get Y", 900, 650) { Owner = Owner };
        d.Hint("Promo otomatis dihitung dari isi keranjang pada satuan dasar. Contoh: beli 2 A gratis 1 B, atau beli 2 A diskon 50% untuk 1 A (produk sama). Diskon mengurangi total setelah diskon manual/poin/tier dan sebelum voucher/pajak.");
        var list = d.Field("Daftar promo", new ListBox { Height = 340, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetAll();
        void Edit(BundlePromo? existing)
        {
            var e = new TradingDialog(existing is null ? "Tambah Promo Bundle" : "Ubah Promo Bundle", 560, 700) { Owner = d };
            var name = e.Field("Nama promo", new HintBox { Hint = "Contoh: Beli 2 gratis 1", Text = existing?.Name ?? "", MaxLength = 100 });
            var buy = e.Field("Produk yang dibeli", new ComboBox { DisplayMemberPath = "Name" });
            Placeholder.SetText(buy, "Ketik nama atau barcode produk");
            ProductSearch.Attach(buy, q => products.GetAll(query: q, limit: 100));
            if (existing is not null) buy.SelectedItem = products.GetById(existing.BuyProductId);
            var buyQty = e.Field("Jumlah beli (satuan dasar)", new HintBox { Hint = "Contoh: 2", Text = (existing?.BuyQty ?? 2).ToString() });
            var free = e.Field("Produk gratis / diskon", new ComboBox { DisplayMemberPath = "Name" });
            Placeholder.SetText(free, "Ketik nama atau barcode produk");
            ProductSearch.Attach(free, q => products.GetAll(query: q, limit: 100));
            if (existing is not null) free.SelectedItem = products.GetById(existing.FreeProductId);
            var freeQty = e.Field("Jumlah gratis / diskon (satuan dasar)", new HintBox { Hint = "Contoh: 1", Text = (existing?.FreeQty ?? 1).ToString() });
            var percent = e.Field("Diskon untuk barang gratis (%)", new HintBox { Hint = "100 = gratis penuh", Text = (existing?.DiscountPercent ?? 100).ToString() });
            var starts = e.Field("Mulai berlaku", new DatePicker { SelectedDate = existing?.StartsAt ?? DateTime.Today });
            var ends = e.Field("Berakhir", new DatePicker { SelectedDate = existing?.EndsAt ?? DateTime.Today.AddMonths(1) });
            var active = e.Field("Status", new CheckBox { Content = "Aktif", IsChecked = existing?.Active ?? true });
            e.Action("Simpan", () =>
            {
                if (buy.SelectedItem is not Product bp || free.SelectedItem is not Product fp ||
                    !long.TryParse(buyQty.Text, out var bq) || !long.TryParse(freeQty.Text, out var fq) ||
                    !int.TryParse(percent.Text, out var pc) || starts.SelectedDate is null || ends.SelectedDate is null)
                    throw new InvalidOperationException("Pilih produk dan isi jumlah/persen/tanggal yang valid.");
                repo.Save(new BundlePromo
                {
                    Id = existing?.Id ?? 0, Name = name.Text, BuyProductId = bp.Id, BuyQty = bq,
                    FreeProductId = fp.Id, FreeQty = fq, DiscountPercent = pc,
                    StartsAt = starts.SelectedDate.Value, EndsAt = ends.SelectedDate.Value, Active = active.IsChecked == true
                });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is BundlePromo p) Edit(p); });
        d.Action("Hapus", () =>
        {
            if (list.SelectedItem is not BundlePromo p) throw new InvalidOperationException("Pilih promo terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus promo {p.Name}?", "Hapus Promo", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(p.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ManageVouchers()
    {
        var repo = new VoucherRepository();
        var d = new TradingDialog("Voucher", 900, 640) { Owner = Owner };
        d.Hint("Kode voucher tidak membedakan huruf besar/kecil. Kuota 0 berarti tanpa batas. Voucher yang pernah dipakai tidak dapat dihapus; nonaktifkan agar riwayat tetap utuh.");
        var list = d.Field("Daftar voucher", new ListBox { Height = 340, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetAll();
        void Edit(Voucher? existing)
        {
            var e = new TradingDialog(existing is null ? "Tambah Voucher" : "Ubah Voucher", 540, 720) { Owner = d };
            var code = e.Field("Kode voucher", new HintBox { Hint = "Contoh: HEMAT10", Text = existing?.Code ?? "", MaxLength = 40 });
            var name = e.Field("Nama", new HintBox { Hint = "Contoh: Diskon akhir pekan", Text = existing?.Name ?? "", MaxLength = 100 });
            var kind = e.Field("Jenis", new ComboBox { ItemsSource = new[] { "nominal", "percent" }, SelectedItem = existing?.Kind ?? "nominal" });
            var value = e.Field("Nilai (Rp atau %)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 10000 atau 10", Text = (existing?.Value ?? 0).ToString() }));
            var min = e.Field("Minimal belanja (Rp)", MoneyInput.Enable(new HintBox { Hint = "0 = tanpa minimal", Text = (existing?.MinPurchase ?? 0).ToString() }));
            var max = e.Field("Maksimal diskon persen (Rp, 0 = tanpa batas)", MoneyInput.Enable(new HintBox { Hint = "Khusus voucher persen", Text = (existing?.MaxDiscount ?? 0).ToString() }));
            var limit = e.Field("Kuota pemakaian (0 = tanpa batas)", new HintBox { Hint = "Contoh: 100", Text = (existing?.UsageLimit ?? 0).ToString() });
            var starts = e.Field("Mulai berlaku", new DatePicker { SelectedDate = existing?.StartsAt ?? DateTime.Today });
            var ends = e.Field("Berakhir", new DatePicker { SelectedDate = existing?.EndsAt ?? DateTime.Today.AddMonths(1) });
            var member = e.Field("Khusus member", new CheckBox { Content = "Hanya untuk member terdaftar", IsChecked = existing?.MemberOnly ?? false });
            var active = e.Field("Status", new CheckBox { Content = "Aktif", IsChecked = existing?.Active ?? true });
            e.Action("Simpan", () =>
            {
                if (!Money.TryParse(value.Text, out var v) || !Money.TryParse(min.Text, out var mn) || !Money.TryParse(max.Text, out var mx) ||
                    !long.TryParse(limit.Text, out var lim) || starts.SelectedDate is null || ends.SelectedDate is null)
                    throw new InvalidOperationException("Isi angka dan tanggal yang valid.");
                repo.Save(new Voucher
                {
                    Id = existing?.Id ?? 0, Code = code.Text, Name = name.Text, Kind = kind.SelectedItem as string ?? "nominal",
                    Value = v, MinPurchase = mn, MaxDiscount = mx, UsageLimit = lim, StartsAt = starts.SelectedDate.Value,
                    EndsAt = ends.SelectedDate.Value, MemberOnly = member.IsChecked == true, Active = active.IsChecked == true
                });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is Voucher v) Edit(v); });
        d.Action("Aktif / Nonaktif", () =>
        {
            if (list.SelectedItem is not Voucher v) throw new InvalidOperationException("Pilih voucher terlebih dahulu.");
            repo.SetActive(v.Id, !v.Active); Load();
        });
        d.Action("Hapus", () =>
        {
            if (list.SelectedItem is not Voucher v) throw new InvalidOperationException("Pilih voucher terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus voucher {v.Code}?", "Hapus Voucher", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(v.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ManageGiftCards()
    {
        var repo = new GiftCardRepository();
        var d = new TradingDialog("Gift Card", 900, 640) { Owner = Owner };
        d.Hint("Gift card adalah saldo prabayar lokal. Saat checkout pilih metode pembayaran Gift Card lalu masukkan kodenya. Saldo tidak dapat negatif.");
        var list = d.Field("Daftar gift card", new ListBox { Height = 340, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetAll();
        GiftCard Selected() => list.SelectedItem as GiftCard ?? throw new InvalidOperationException("Pilih gift card terlebih dahulu.");
        d.Action("Buat", () =>
        {
            var e = new TradingDialog("Buat Gift Card", 480, 460) { Owner = d };
            var code = e.Field("Kode unik", new HintBox { Hint = "Contoh: GC-0001", MaxLength = 40 });
            var balance = e.Field("Saldo awal (Rp)", MoneyInput.Enable(new HintBox { Hint = "0 = kartu kosong", Text = "0" }));
            var expires = e.Field("Kedaluwarsa (opsional)", new DatePicker());
            e.Action("Simpan", () =>
            {
                if (!Money.TryParse(balance.Text, out var b)) throw new InvalidOperationException("Saldo tidak valid.");
                repo.Create(code.Text, b, expires.SelectedDate); e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        });
        d.Action("Top Up", () =>
        {
            var card = Selected();
            var amountText = TradingDialog.AskText("Top Up Gift Card", $"Nominal top up untuk {card.Code}", "0");
            if (amountText is null || !Money.TryParse(amountText, out var amount) || amount <= 0)
                throw new InvalidOperationException("Nominal top up harus lebih dari nol.");
            repo.TopUp(card.Code, amount, "Top up manual"); Load();
        });
        d.Action("Sesuaikan Saldo", () =>
        {
            var card = Selected();
            var amountText = TradingDialog.AskText("Sesuaikan Saldo", $"Koreksi saldo {card.Code} (boleh negatif, mis. -5000)", "0");
            if (amountText is null || !Money.TryParse(amountText, out var amount) || amount == 0)
                throw new InvalidOperationException("Nominal penyesuaian tidak boleh nol.");
            var note = TradingDialog.AskText("Sesuaikan Saldo", "Alasan penyesuaian saldo") ?? "Koreksi";
            repo.Adjust(card.Code, amount, note); Load();
        });
        d.Action("Aktif / Nonaktif", () =>
        {
            var card = Selected(); repo.SetActive(card.Id, !card.Active); Load();
        });
        d.Action("Riwayat", () =>
        {
            var card = Selected();
            var rows = repo.GetTransactions(card.Id).Select(t => $"{t.CreatedAt:dd/MM/yyyy HH:mm} | {t.Kind} | {t.Amount:+0;-0} | {t.Note}");
            new TextReportWindow("Riwayat Gift Card " + card.Code, string.Join("\n", rows.DefaultIfEmpty("Belum ada transaksi.")), () => { }) { Owner = d }.ShowDialog();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ManageTiers()
    {
        var repo = new MemberTierRepository();
        var d = new TradingDialog("Tier Member", 820, 600) { Owner = Owner };
        d.Hint("Tier dipilih otomatis dari total belanja member (tier dengan minimal belanja tertinggi yang terpenuhi). Diskon tier dihitung setelah diskon transaksi dan potongan poin.");
        var list = d.Field("Daftar tier", new ListBox { Height = 280, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetAll();
        void Edit(MemberTier? existing)
        {
            var e = new TradingDialog(existing is null ? "Tambah Tier" : "Ubah Tier", 480, 480) { Owner = d };
            var name = e.Field("Nama tier", new HintBox { Hint = "Contoh: Gold", Text = existing?.Name ?? "", MaxLength = 60 });
            var min = e.Field("Minimal total belanja (Rp)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 5000000", Text = (existing?.MinSpend ?? 0).ToString() }));
            var discount = e.Field("Diskon tier (%)", new HintBox { Hint = "0-100", Text = (existing?.DiscountPercent ?? 0).ToString() });
            var multiplier = e.Field("Pengali poin (10 = normal, 15 = 1,5x)", new HintBox { Hint = "Contoh: 10", Text = (existing?.PointMultiplier ?? 10).ToString() });
            e.Action("Simpan", () =>
            {
                if (!Money.TryParse(min.Text, out var m) || !int.TryParse(discount.Text, out var disc) || !int.TryParse(multiplier.Text, out var mult))
                    throw new InvalidOperationException("Isi angka tier yang valid.");
                repo.Save(new MemberTier { Id = existing?.Id ?? 0, Name = name.Text, MinSpend = m, DiscountPercent = disc, PointMultiplier = mult });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is MemberTier t) Edit(t); });
        d.Action("Hapus", () =>
        {
            if (list.SelectedItem is not MemberTier t) throw new InvalidOperationException("Pilih tier terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus tier {t.Name}?", "Hapus Tier", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(t.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    // ---------------- LOKASI STOK & PEMASOK ----------------
    internal static FormPanel StockNetworkPage()
    {
        var page = new FormPanel("Lokasi Stok & Pemasok");
        page.Hint("Kelola gudang/toko, transfer stok antar lokasi, dan petakan produk ke pemasok untuk membandingkan harga beli. Toko Utama adalah lokasi default yang tersinkron dengan stok produk.");
        page.Action("Kelola Lokasi", () => ManageLocations());
        page.Action("Transfer Stok", () => TransferStockDialog());
        page.Action("Riwayat Transfer", () => ShowTransfers());
        page.Action("Pemasok per Produk", () => ManageSupplierProducts());
        page.Action("Laporan Nilai & Selisih Lokasi", () => ShowLocationValuation());
        page.Action("Kelola Outlet & Outlet Aktif", () => ManageOutlets());
        page.Action("Laporan per Outlet", () => ShowOutletReport());
        page.Action("Muat Ulang", () => { });
        return page;
    }

    private static void ManageOutlets()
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
            if (list.SelectedItem is not Outlet o) throw new InvalidOperationException("Pilih outlet terlebih dahulu.");
            repo.SetCurrent(o.Id);
            Load();
        });
        d.Action("Buat Database Terpisah", () =>
        {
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
        var rows = new OutletRepository().GetReport(from, to);
        var lines = new List<string> { $"Laporan per outlet {from:dd/MM/yyyy} s/d {to:dd/MM/yyyy}", "" };
        foreach (var row in rows) lines.Add(row.Label);
        lines.Add("");
        lines.Add($"Total omzet: {Money.Format(rows.Sum(r => r.NetSales))} | Total laba kotor: {Money.Format(rows.Sum(r => r.Profit))} | Total biaya: {Money.Format(rows.Sum(r => r.Expenses))}");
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

    private static void ManageLocations()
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

    private static void TransferStockDialog()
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

    private static void ManageSupplierProducts()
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
                if (supplier.SelectedItem is not Supplier s || !Money.TryParse(cost.Text, out var c) || !int.TryParse(lead.Text, out var l))
                    throw new InvalidOperationException("Pilih pemasok dan isi harga/lead time yang valid.");
                repo.Save(p.Id, s.Id, sku.Text, c, l, preferred.IsChecked == true, note.Text);
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        });
        d.Action("Hapus", () =>
        {
            if (list.SelectedItem is not SupplierProduct sp) throw new InvalidOperationException("Pilih pemasok produk terlebih dahulu.");
            repo.Remove(sp.ProductId, sp.SupplierId); Load();
        });
        d.Action("Muat Ulang", Load);
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    // ---------------- KEDALUWARSA & MARKDOWN ----------------
    internal static FormPanel ExpiryPage()
    {
        var page = new FormPanel("Kedaluwarsa & Markdown");
        page.Hint("Batch mendekati kedaluwarsa ditampilkan otomatis. Aturan markdown aktif membuat harga promo sementara per batch yang dibaca kasir sampai tanggal kedaluwarsa.");
        var alerts = new ListBox { Height = 300, DisplayMemberPath = "Label" };
        var applyInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.Gray };
        void LoadAlerts()
        {
            try { alerts.ItemsSource = new ExpiryMarkdownService().GetAlerts(60); }
            catch (Exception ex) { applyInfo.Text = ex.Message; }
        }
        page.Body.Children.Add(new TextBlock { Text = "Batch kedaluwarsa dalam 60 hari", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        page.Body.Children.Add(alerts);
        page.Body.Children.Add(applyInfo);
        page.Action("Aturan Markdown", () => ManageMarkdownRules());
        page.Action("Terapkan Markdown Sekarang", () =>
        {
            var count = new ExpiryMarkdownService().ApplyDue();
            applyInfo.Text = $"{count} batch diberi harga markdown. Aturan lama yang batch-nya habis dinonaktifkan.";
            LoadAlerts();
        });
        page.Action("Muat Ulang", LoadAlerts);
        page.Reload = LoadAlerts;
        LoadAlerts();
        return page;
    }

    private static void ManageMarkdownRules()
    {
        var repo = new ExpiryMarkdownService();
        var d = new TradingDialog("Aturan Markdown Kedaluwarsa", 780, 580) { Owner = Owner };
        d.Hint("Jika beberapa aturan cocok, diskon terbesar yang dipakai. Markdown dibuat sebagai aturan harga sementara per batch dan tidak mengubah harga dasar produk.");
        var list = d.Field("Aturan", new ListBox { Height = 260, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetRules();
        void Edit(MarkdownRule? existing)
        {
            var e = new TradingDialog(existing is null ? "Tambah Aturan" : "Ubah Aturan", 480, 460) { Owner = d };
            var name = e.Field("Nama aturan", new HintBox { Hint = "Contoh: H-2 diskon 15%", Text = existing?.Name ?? "", MaxLength = 80 });
            var days = e.Field("Berlaku mulai H- (hari sebelum kedaluwarsa)", new HintBox { Hint = "1-365", Text = (existing?.DaysBefore ?? 1).ToString() });
            var percent = e.Field("Diskon (%)", new HintBox { Hint = "1-90", Text = (existing?.DiscountPercent ?? 10).ToString() });
            var active = e.Field("Status", new CheckBox { Content = "Aktif", IsChecked = existing?.Active ?? true });
            e.Action("Simpan", () =>
            {
                if (!int.TryParse(days.Text, out var dd) || !int.TryParse(percent.Text, out var pp))
                    throw new InvalidOperationException("Isi hari dan persen diskon yang valid.");
                repo.SaveRule(new MarkdownRule { Id = existing?.Id ?? 0, Name = name.Text, DaysBefore = dd, DiscountPercent = pp, Active = active.IsChecked == true });
                e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        }
        d.Action("Tambah", () => Edit(null));
        d.Action("Ubah", () => { if (list.SelectedItem is MarkdownRule r) Edit(r); });
        d.Action("Hapus", () =>
        {
            if (list.SelectedItem is not MarkdownRule r) throw new InvalidOperationException("Pilih aturan terlebih dahulu.");
            repo.DeleteRule(r.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    // ---------------- DATA, BACKUP MULTI-TUJUAN, IMPOR/EKSPOR ----------------
    internal static FormPanel DataExchangePage(SettingsRepository settings)
    {
        var page = new FormPanel("Data & Ekspor");
        page.Hint("Backup terenkripsi dapat disalin otomatis ke beberapa folder USB/network share. Paket sinkronisasi (.heeposync) berisi master data produk, member, pemasok, voucher, dan gift card yang terenkripsi dengan kunci backup lokal.");
        var destinations = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 72,
            Text = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(settings))
        };
        page.Field("Folder backup tambahan (satu folder per baris: USB / network share)", destinations);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) };
        page.Body.Children.Add(status);
        page.Action("Simpan Tujuan", () =>
        {
            BackupDestinationsService.SaveDestinations(settings, destinations.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            status.Text = "Daftar folder tujuan backup disimpan.";
        });
        page.Action("Backup & Salin ke Semua", () =>
        {
            var backup = new BackupService(settings).BackupNow();
            if (!backup.Success) throw new InvalidOperationException(backup.Message);
            var results = BackupDestinationsService.CopyLatestToAll(settings);
            status.Text = results.Count == 0
                ? "Backup selesai. Belum ada folder tujuan tambahan."
                : "Backup selesai.\n" + string.Join("\n", results.Select(r => (r.Success ? "OK  " : "GAGAL  ") + r.Folder + ": " + r.Message));
        });
        page.Action("Ekspor Paket Sync", () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync", FileName = $"heepos-sync-{DateTime.Today:yyyyMMdd}.heeposync" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Export(dialog.FileName);
            status.Text = $"Paket sync diekspor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok, {summary.Vouchers} voucher, {summary.GiftCards} gift card.";
        });
        page.Action("Ekspor Paket Delta (7 hari)", () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync", FileName = $"heepos-delta-{DateTime.Today:yyyyMMdd}.heeposync" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Export(dialog.FileName, DateTime.Now.AddDays(-7));
            status.Text = $"Paket delta 7 hari diekspor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok, {summary.Vouchers} voucher, {summary.GiftCards} gift card.";
        });
        page.Action("Impor Paket Sync", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync|Semua file (*.*)|*.*" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Import(dialog.FileName);
            status.Text = $"Paket sync diimpor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok.";
        });
        page.Action("Impor Katalog Produk + Satuan (Excel)", () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
            if (open.ShowDialog() != true) return;
            var result = new LocalDataExchangeService().ImportCatalog(open.FileName);
            status.Text = $"Impor katalog: {result.Added} ditambah, {result.Updated} diperbarui, {result.Skipped} dilewati." +
                (result.Errors.Count > 0 ? "\n" + string.Join("\n", result.Errors.Take(10)) : "");
        });
        page.Action("Unduh Template Katalog (Produk+Satuan)", () =>
        {
            var save = new Microsoft.Win32.SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = "template-katalog-heepos.xlsx" };
            if (save.ShowDialog() != true) return;
            LocalDataExchangeService.WriteCatalogTemplate(save.FileName);
            status.Text = "Template katalog (sheet Produk dan Satuan) disimpan: " + save.FileName;
        });
        page.Action("Ekspor Riwayat Penjualan (Excel)", () =>
        {
            var save = new Microsoft.Win32.SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = $"riwayat-penjualan-{DateTime.Today:yyyyMMdd}.xlsx" };
            if (save.ShowDialog() != true) return;
            new LocalDataExchangeService().ExportSalesHistory(save.FileName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Riwayat penjualan 30 hari (sheet Penjualan, Item, Pembayaran) disimpan: " + save.FileName;
        });
        page.Action("Impor Member (Excel)", () => ImportWithTemplate("Member", LocalDataExchangeService.WriteMemberTemplate, path => new LocalDataExchangeService().ImportMembers(path), status));
        page.Action("Impor Pemasok (Excel)", () => ImportWithTemplate("Pemasok", LocalDataExchangeService.WriteSupplierTemplate, path => new LocalDataExchangeService().ImportSuppliers(path), status));
        page.Action("Impor Satuan Produk (Excel)", () => ImportWithTemplate("Satuan", LocalDataExchangeService.WriteUnitTemplate, path => new LocalDataExchangeService().ImportUnits(path), status));
        page.Action("Ekspor CSV Akuntansi", () =>
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor CSV akuntansi 30 hari terakhir" };
            if (folder.ShowDialog() != true) return;
            var files = new LocalDataExchangeService().ExportAccountingCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = $"{files.Count} file CSV disimpan:\n" + string.Join("\n", files);
        });
        page.Action("Ekspor Jurnal Umum (CSV)", () =>
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor jurnal umum 30 hari terakhir" };
            if (folder.ShowDialog() != true) return;
            var path = new LocalDataExchangeService().ExportGeneralLedgerCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Jurnal umum (debit=kredit) disimpan: " + path;
        });
        page.Action("Ekspor Jurnal Format Import Akuntansi", () =>
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor jurnal berkode akun (30 hari terakhir)" };
            if (folder.ShowDialog() != true) return;
            var path = new LocalDataExchangeService().ExportCodedJournalCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Jurnal format import akuntansi (KodeAkun) disimpan: " + path;
        });
        page.Action("Muat Ulang", () => destinations.Text = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(settings)));
        page.Reload = () => destinations.Text = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(settings));
        return page;
    }

    private static void ImportWithTemplate(string name, Action<string> writeTemplate, Func<string, ImportResult> import, TextBlock status)
    {
        var d = new TradingDialog("Impor " + name, 520, 260) { Owner = Owner };
        d.Hint($"Pilih file Excel berisi data {name}, atau unduh template terlebih dahulu.");
        string? selected = null;
        var label = d.Field("File", new TextBox { IsReadOnly = true, Text = "Belum dipilih", TextWrapping = TextWrapping.Wrap });
        d.Action("Unduh Template", () =>
        {
            var save = new Microsoft.Win32.SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = $"template-{name.ToLowerInvariant()}.xlsx" };
            if (save.ShowDialog() != true) return;
            writeTemplate(save.FileName);
            label.Text = "Template disimpan: " + save.FileName;
        });
        d.Action("Pilih File", () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
            if (open.ShowDialog() != true) return;
            selected = open.FileName; label.Text = selected;
        });
        d.Action("Impor", () =>
        {
            if (selected is null) throw new InvalidOperationException("Pilih file Excel terlebih dahulu.");
            var result = import(selected);
            status.Text = $"Impor {name}: {result.Added} ditambah, {result.Updated} diperbarui, {result.Skipped} dilewati." +
                (result.Errors.Count > 0 ? "\n" + string.Join("\n", result.Errors.Take(10)) : "");
            d.Hint(status.Text);
            d.DialogResult = true;
        });
        d.Action("Tutup", () => d.Close());
        d.ShowDialog();
    }

    // ---------------- SINKRONISASI LAN ----------------
    internal static FormPanel SyncPage(SettingsRepository settings)
    {
        var page = new FormPanel("Sinkronisasi LAN");
        page.Hint("Mode Host: komputer ini menjadi pusat data lokal dan menerima penjualan terminal. Mode Terminal: database tetap lokal (local-first); penjualan disimpan saat offline lalu dikirim otomatis ke host saat terhubung. Komunikasi terenkripsi AES-256-GCM dengan kode pasangan.");
        var mode = new ComboBox { ItemsSource = new[] { "Mandiri (offline lokal)", "Host LAN", "Terminal LAN" } };
        var device = new HintBox { Hint = "Nama komputer ini", MaxLength = 60 };
        var port = new HintBox { Hint = "Contoh: 47777", MaxLength = 5 };
        var pairCode = new HintBox { Hint = "Kode pasangan host / terminal", MaxLength = 20 };
        var address = new HintBox { Hint = "Contoh: 192.168.1.10:47777", MaxLength = 120 };
        var auto = new CheckBox { Content = "Sinkronkan otomatis setiap 3 detik (mode terminal)" };
        var syncOutletCode = new HintBox { Hint = "Contoh: PUSAT atau CABANG2 (kosong = outlet aktif perangkat)", MaxLength = 20 };
        var syncTls = new CheckBox { Content = "Gunakan TLS bersertifikat (self-signed, dipin terminal) untuk koneksi LAN" };
        var dashboardEnabled = new CheckBox { Content = "Aktifkan dasbor web pemilik di host (read-only, dilindungi kode pasangan)" };
        var dashboardPort = new HintBox { Hint = "Contoh: 47778", MaxLength = 5 };
        var dashboardTls = new CheckBox { Content = "Gunakan HTTPS/TLS untuk dasbor web" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 10, 0, 0) };
        var hostInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        void Load()
        {
            mode.SelectedIndex = settings.SyncMode switch { "host" => 1, "terminal" => 2, _ => 0 };
            device.Text = settings.SyncDeviceName;
            port.Text = settings.SyncHostPort.ToString();
            pairCode.Text = settings.SyncPairCode;
            address.Text = settings.SyncHostAddress;
            auto.IsChecked = settings.SyncAuto;
            dashboardEnabled.IsChecked = settings.DashboardEnabled;
            dashboardPort.Text = settings.DashboardPort.ToString();
            syncTls.IsChecked = settings.SyncTls;
            dashboardTls.IsChecked = settings.DashboardTls;
            syncOutletCode.Text = settings.SyncOutletCode;
            status.Text = string.IsNullOrWhiteSpace(settings.SyncLastStatus) ? "Belum ada sinkronisasi." : "Status: " + settings.SyncLastStatus;
            UpdateHostInfo();
        }
        void UpdateHostInfo()
        {
            if (settings.SyncMode != "host")
            {
                hostInfo.Text = SyncRuntime.HostRunning
                    ? $"Host LAN masih berjalan di port {SyncRuntime.HostPort}."
                    : "Host LAN tidak aktif.";
                return;
            }
            var addresses = SyncRuntime.LocalAddresses();
            var dashboardText = "";
            if (settings.DashboardEnabled)
            {
                var dport = SyncRuntime.DashboardRunning ? SyncRuntime.DashboardPort : settings.DashboardPort;
                var ip = addresses.FirstOrDefault() ?? "127.0.0.1";
                var scheme = SyncRuntime.DashboardRunning ? (SyncRuntime.DashboardTls ? "https" : "http") : (settings.DashboardTls ? "https" : "http");
                dashboardText = SyncRuntime.DashboardRunning
                    ? $" Dasbor web AKTIF: {scheme}://{ip}:{dport}/?code={settings.SyncPairCode} (buka dari ponsel di Wi-Fi yang sama)."
                    : " Dasbor web belum aktif.";
            }
            var tlsText = SyncRuntime.HostRunning && SyncRuntime.HostTls
                ? $" TLS aktif; fingerprint sertifikat host: {SyncRuntime.HostCertificateFingerprint}. "
                : "";
            hostInfo.Text = (SyncRuntime.HostRunning ? $"Host AKTIF di port {SyncRuntime.HostPort}. " : "Host belum aktif. ") +
                $"Kode pasangan: {settings.SyncPairCode}. Alamat LAN: {string.Join(", ", addresses.DefaultIfEmpty("127.0.0.1"))}. " + tlsText +
                "Izinkan port ini (dan port dasbor) di Windows Firewall jaringan privat." + dashboardText;
        }
        page.Field("Mode perangkat", mode);
        page.Field("Nama perangkat", device);
        page.Field("Port host LAN", port);
        page.Field("Kode pasangan", pairCode);
        page.Field("Alamat host (khusus terminal)", address);
        page.Field("Kode outlet di host (khusus terminal; kosong = outlet aktif perangkat)", syncOutletCode);
        page.Body.Children.Add(auto);
        page.Body.Children.Add(syncTls);
        page.Field("Port dasbor web pemilik", dashboardPort);
        page.Body.Children.Add(dashboardEnabled);
        page.Body.Children.Add(dashboardTls);
        page.Body.Children.Add(hostInfo);
        page.Body.Children.Add(status);
        void Save()
        {
            OperatorSession.RequireOwner();
            if (!int.TryParse(port.Text.Trim(), out var p) || p is < 1024 or > 65535)
                throw new InvalidOperationException("Port host harus 1024-65535.");
            if (!int.TryParse(dashboardPort.Text.Trim(), out var dp) || dp is < 1024 or > 65535)
                throw new InvalidOperationException("Port dasbor web harus 1024-65535.");
            if (dp == p) throw new InvalidOperationException("Port dasbor web harus berbeda dari port host LAN.");
            var selectedMode = mode.SelectedIndex switch { 1 => "host", 2 => "terminal", _ => "standalone" };
            var code = pairCode.Text.Trim().ToUpperInvariant();
            if (selectedMode != "standalone" && code.Length < 4)
                throw new InvalidOperationException("Kode pasangan minimal 4 karakter untuk mode Host/Terminal.");
            if (selectedMode == "terminal" && address.Text.Trim().Length == 0)
                throw new InvalidOperationException("Alamat host LAN wajib diisi untuk mode Terminal.");
            settings.SetMany([
                ("sync.mode", selectedMode), ("sync.device_name", device.Text.Trim()), ("sync.host_port", (long)p),
                ("sync.pair_code", code), ("sync.host_address", address.Text.Trim()), ("sync.auto_sync", auto.IsChecked == true),
                ("sync.tls", syncTls.IsChecked == true), ("sync.outlet_code", syncOutletCode.Text.Trim().ToUpperInvariant()),
                ("dashboard.enabled", dashboardEnabled.IsChecked == true), ("dashboard.port", (long)dp),
                ("dashboard.tls", dashboardTls.IsChecked == true)
            ], "Pengaturan sinkronisasi LAN diperbarui");
            SyncRuntime.Restart(settings);
            page.Hint("Pengaturan sinkronisasi disimpan dan diterapkan.");
            Load();
        }
        page.Action("Simpan & Terapkan", Save);
        page.Action("Mulai / Ulangi Host", () =>
        {
            OperatorSession.RequireOwner();
            settings.SyncMode = "host";
            if (string.IsNullOrWhiteSpace(settings.SyncPairCode)) LanSyncService.EnsurePairCode(settings);
            if (!int.TryParse(port.Text.Trim(), out var p) || p is < 1024 or > 65535) throw new InvalidOperationException("Port host tidak valid.");
            if (!int.TryParse(dashboardPort.Text.Trim(), out var dp) || dp is < 1024 or > 65535) throw new InvalidOperationException("Port dasbor web tidak valid.");
            if (dp == p) throw new InvalidOperationException("Port dasbor web harus berbeda dari port host LAN.");
            settings.SyncHostPort = p;
            settings.SyncDeviceName = device.Text.Trim();
            settings.SyncTls = syncTls.IsChecked == true;
            settings.DashboardEnabled = dashboardEnabled.IsChecked == true;
            settings.DashboardPort = dp;
            settings.DashboardTls = dashboardTls.IsChecked == true;
            SyncRuntime.Restart(settings);
            Load();
        });
        page.Action("Sinkronkan Sekarang", () =>
        {
            var result = SyncRuntime.SyncNowManual(settings);
            if (result is null) throw new InvalidOperationException("Mode perangkat bukan Terminal atau sinkronisasi otomatis dimatikan.");
            status.Text = "Sinkron selesai. Katalog diperbarui.";
            Load();
        });
        page.Action("Tes Koneksi Host", () =>
        {
            var host = address.Text.Trim();
            var code = pairCode.Text.Trim().ToUpperInvariant();
            if (host.Length == 0 || code.Length == 0) throw new InvalidOperationException("Isi alamat dan kode pasangan host.");
            var response = LanSyncService.SendRequest(host, code, new LanRequest { Type = "ping", DeviceName = device.Text.Trim() });
            if (!response.Ok) throw new InvalidOperationException(response.Error);
            page.Hint($"Host terhubung: {response.HostName} (perangkat {response.HostDeviceId}).");
        });
        page.Action("Hentikan Host / Sync", () =>
        {
            SyncRuntime.Stop();
            Load();
        });
        page.Action("Riwayat Konflik Sinkronisasi", () => ShowSyncConflicts());
        page.Action("Muat Ulang", Load);
        page.Reload = Load;
        Load();
        return page;
    }

    private static void ShowSyncConflicts()
    {
        var repo = new SyncRepository();
        var d = new TradingDialog("Antrean Konflik Sinkronisasi", 920, 620) { Owner = Owner };
        d.Hint("Konflik terjadi bila perubahan master dari terminal lebih lama daripada data host. Pilih konflik lalu terapkan data terminal secara paksa atau pertahankan data host. Konflik yang selesai hilang dari daftar.");
        var list = d.Field("Konflik belum selesai", new ListBox { Height = 360, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetConflicts(300);
        d.Action("Terapkan Data Terminal", () =>
        {
            if (list.SelectedItem is not SyncConflict c) throw new InvalidOperationException("Pilih konflik terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Terapkan paksa data terminal untuk {c.Entity} {c.EntityUuid}?\nData host saat ini akan ditimpa.", "Terapkan Data Terminal", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            LanSyncService.AcceptConflictPayload(c);
            Load();
        });
        d.Action("Pertahankan Data Host", () =>
        {
            if (list.SelectedItem is not SyncConflict c) throw new InvalidOperationException("Pilih konflik terlebih dahulu.");
            repo.DismissConflict(c.Id);
            Load();
        });
        d.Action("Muat Ulang", Load);
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }
}
