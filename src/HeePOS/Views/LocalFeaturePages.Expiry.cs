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
    // ---------------- KEDALUWARSA & MARKDOWN ----------------
    internal static FormPanel ExpiryPage(ViewModels.DialogService dialogs)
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
        page.Action("Aturan Markdown", () => ManageMarkdownRules(dialogs));
        page.Action("Terapkan Markdown Sekarang", () =>
        {
            if (!RequireManager(dialogs)) return;
            var count = new ExpiryMarkdownService().ApplyDue();
            applyInfo.Text = $"{count} batch diberi harga markdown. Aturan lama yang batch-nya habis dinonaktifkan.";
            LoadAlerts();
        });
        page.Action("Muat Ulang", LoadAlerts);
        page.Reload = LoadAlerts;
        LoadAlerts();
        return page;
    }

    private static void ManageMarkdownRules(ViewModels.DialogService dialogs)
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
                if (!RequireManager(dialogs)) return;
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
            if (!RequireManager(dialogs)) return;
            if (list.SelectedItem is not MarkdownRule r) throw new InvalidOperationException("Pilih aturan terlebih dahulu.");
            repo.DeleteRule(r.Id); Load();
        });
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }
}
