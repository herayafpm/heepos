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
    // ---------------- PROMO, GIFT CARD, TIER ----------------
    internal static FormPanel PromoPage(ViewModels.DialogService dialogs)
    {
        var page = new FormPanel("Promo & Member");
        page.Hint("Voucher kode, gift card prabayar, dan tier member dihitung lokal saat checkout. Voucher/gift card dapat dipakai bersama kasir; tier memberi diskon otomatis sesuai total belanja member.");
        page.Action("Kelola Voucher", () => ManageVouchers(dialogs));
        page.Action("Kelola Gift Card", () => ManageGiftCards(dialogs));
        page.Action("Kelola Tier Member", () => ManageTiers(dialogs));
        page.Action("Kelola Bundle / Buy X Get Y", () => ManageBundlePromos(dialogs));
        page.Action("Muat Ulang", () => { });
        return page;
    }

    private static void ManageBundlePromos(ViewModels.DialogService dialogs)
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
                if (!RequireManager(dialogs)) return;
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
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not BundlePromo p) throw new InvalidOperationException("Pilih promo terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus promo {p.Name}?", "Hapus Promo", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(p.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ManageVouchers(ViewModels.DialogService dialogs)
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
                if (!RequireManager(dialogs)) return;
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
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not Voucher v) throw new InvalidOperationException("Pilih voucher terlebih dahulu.");
            repo.SetActive(v.Id, !v.Active); Load();
        });
        d.Action("Hapus", () =>
        {
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not Voucher v) throw new InvalidOperationException("Pilih voucher terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus voucher {v.Code}?", "Hapus Voucher", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(v.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }

    private static void ManageGiftCards(ViewModels.DialogService dialogs)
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
                if (!RequireManager(dialogs)) return;
                if (!Money.TryParse(balance.Text, out var b)) throw new InvalidOperationException("Saldo tidak valid.");
                repo.Create(code.Text, b, expires.SelectedDate); e.DialogResult = true;
            });
            if (e.ShowDialog() == true) Load();
        });
        d.Action("Top Up", () =>
        {
            if (!RequireManager(dialogs)) return;
            var card = Selected();
            var amountText = TradingDialog.AskText("Top Up Gift Card", $"Nominal top up untuk {card.Code}", "0");
            if (amountText is null || !Money.TryParse(amountText, out var amount) || amount <= 0)
                throw new InvalidOperationException("Nominal top up harus lebih dari nol.");
            repo.TopUp(card.Code, amount, "Top up manual"); Load();
        });
        d.Action("Sesuaikan Saldo", () =>
        {
            if (!RequireManager(dialogs)) return;
            var card = Selected();
            var amountText = TradingDialog.AskText("Sesuaikan Saldo", $"Koreksi saldo {card.Code} (boleh negatif, mis. -5000)", "0");
            if (amountText is null || !Money.TryParse(amountText, out var amount) || amount == 0)
                throw new InvalidOperationException("Nominal penyesuaian tidak boleh nol.");
            var note = TradingDialog.AskText("Sesuaikan Saldo", "Alasan penyesuaian saldo") ?? "Koreksi";
            repo.Adjust(card.Code, amount, note); Load();
        });
        d.Action("Aktif / Nonaktif", () =>
        {
            if (!RequireManager(dialogs)) return;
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

    private static void ManageTiers(ViewModels.DialogService dialogs)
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
                if (!RequireManager(dialogs)) return;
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
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not MemberTier t) throw new InvalidOperationException("Pilih tier terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Hapus tier {t.Name}?", "Hapus Tier", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(t.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }
}
