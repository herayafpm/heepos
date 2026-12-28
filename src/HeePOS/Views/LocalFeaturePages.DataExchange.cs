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
    // ---------------- DATA, BACKUP MULTI-TUJUAN, IMPOR/EKSPOR ----------------
    internal static FormPanel DataExchangePage(SettingsRepository settings, ViewModels.DialogService dialogs)
    {
        var page = new FormPanel("Data & Ekspor");
        page.Hint("Backup terenkripsi dapat disalin otomatis ke beberapa folder USB/network share. Paket sinkronisasi (.heeposync) berisi master data produk, member, pemasok, voucher, dan gift card yang terenkripsi dengan kunci backup lokal.");
        var destinations = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 72,
            Text = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(settings))
        };
        page.Field("Folder backup tambahan (satu folder per baris: USB / network share)", destinations);
        var autoCopy = new CheckBox
        {
            Content = "Salin otomatis backup terbaru ke semua folder tujuan setelah backup terjadwal/berhasil",
            IsChecked = BackupDestinationsService.AutoCopyEnabled(settings)
        };
        page.Body.Children.Add(autoCopy);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) };
        status.Text = BackupDestinationsService.StatusText(settings);
        page.Body.Children.Add(status);
        void LoadDestinations()
        {
            destinations.Text = string.Join(Environment.NewLine, BackupDestinationsService.GetDestinations(settings));
            autoCopy.IsChecked = BackupDestinationsService.AutoCopyEnabled(settings);
            status.Text = BackupDestinationsService.StatusText(settings);
        }
        page.Action("Simpan Tujuan", () =>
        {
            if (!RequireManager(dialogs)) return;
            BackupDestinationsService.SetAutoCopy(settings, autoCopy.IsChecked == true);
            BackupDestinationsService.SaveDestinations(settings, destinations.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            status.Text = "Daftar folder tujuan backup disimpan.\n" + BackupDestinationsService.StatusText(settings);
        });
        page.Action("Backup & Salin ke Semua", () =>
        {
            if (!RequireManager(dialogs)) return;
            var backup = new BackupService(settings).BackupNow();
            if (!backup.Success) throw new InvalidOperationException(backup.Message);
            var results = backup.Destinations.Count > 0
                ? backup.Destinations.ToList()
                : BackupDestinationsService.CopyLatestToAll(settings);
            status.Text = results.Count == 0
                ? "Backup selesai. Belum ada folder tujuan tambahan."
                : "Backup selesai.\n" + string.Join("\n", results.Select(r => (r.Success ? "OK  " : "GAGAL  ") + r.Folder + ": " + r.Message));
        });
        page.Action("Ekspor Paket Sync", () =>
        {
            if (!RequireManager(dialogs)) return;
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync", FileName = $"heepos-sync-{DateTime.Today:yyyyMMdd}.heeposync" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Export(dialog.FileName);
            status.Text = $"Paket sync diekspor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok, {summary.Vouchers} voucher, {summary.GiftCards} gift card.";
        });
        page.Action("Ekspor Paket Delta (7 hari)", () =>
        {
            if (!RequireManager(dialogs)) return;
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync", FileName = $"heepos-delta-{DateTime.Today:yyyyMMdd}.heeposync" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Export(dialog.FileName, DateTime.Now.AddDays(-7));
            status.Text = $"Paket delta 7 hari diekspor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok, {summary.Vouchers} voucher, {summary.GiftCards} gift card.";
        });
        page.Action("Impor Paket Sync", () =>
        {
            if (!RequireManager(dialogs)) return;
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Paket HeePOS (*.heeposync)|*.heeposync|Semua file (*.*)|*.*" };
            if (dialog.ShowDialog() != true) return;
            var summary = new SyncPackageService().Import(dialog.FileName);
            status.Text = $"Paket sync diimpor: {summary.Products} produk, {summary.Members} member, {summary.Suppliers} pemasok.";
        });
        page.Action("Impor Katalog Produk + Satuan (Excel)", () =>
        {
            if (!RequireManager(dialogs)) return;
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
            if (!RequireManager(dialogs)) return;
            var save = new Microsoft.Win32.SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = $"riwayat-penjualan-{DateTime.Today:yyyyMMdd}.xlsx" };
            if (save.ShowDialog() != true) return;
            new LocalDataExchangeService().ExportSalesHistory(save.FileName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Riwayat penjualan 30 hari (sheet Penjualan, Item, Pembayaran) disimpan: " + save.FileName;
        });
        page.Action("Impor Member (Excel)", () => ImportWithTemplate("Member", LocalDataExchangeService.WriteMemberTemplate, path => new LocalDataExchangeService().ImportMembers(path), status, dialogs));
        page.Action("Impor Pemasok (Excel)", () => ImportWithTemplate("Pemasok", LocalDataExchangeService.WriteSupplierTemplate, path => new LocalDataExchangeService().ImportSuppliers(path), status, dialogs));
        page.Action("Impor Satuan Produk (Excel)", () => ImportWithTemplate("Satuan", LocalDataExchangeService.WriteUnitTemplate, path => new LocalDataExchangeService().ImportUnits(path), status, dialogs));
        page.Action("Ekspor CSV Akuntansi", () =>
        {
            if (!RequireManager(dialogs)) return;
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor CSV akuntansi 30 hari terakhir" };
            if (folder.ShowDialog() != true) return;
            var files = new LocalDataExchangeService().ExportAccountingCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = $"{files.Count} file CSV disimpan:\n" + string.Join("\n", files);
        });
        page.Action("Ekspor Jurnal Umum (CSV)", () =>
        {
            if (!RequireManager(dialogs)) return;
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor jurnal umum 30 hari terakhir" };
            if (folder.ShowDialog() != true) return;
            var path = new LocalDataExchangeService().ExportGeneralLedgerCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Jurnal umum (debit=kredit) disimpan: " + path;
        });
        page.Action("Ekspor Jurnal Format Import Akuntansi", () =>
        {
            if (!RequireManager(dialogs)) return;
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Pilih folder ekspor jurnal berkode akun (30 hari terakhir)" };
            if (folder.ShowDialog() != true) return;
            var path = new LocalDataExchangeService().ExportCodedJournalCsv(folder.FolderName, DateTime.Today.AddDays(-30), DateTime.Today);
            status.Text = "Jurnal format import akuntansi (KodeAkun) disimpan: " + path;
        });
        page.Action("Muat Ulang", LoadDestinations);
        page.Reload = LoadDestinations;
        return page;
    }

    private static void ImportWithTemplate(string name, Action<string> writeTemplate, Func<string, ImportResult> import, TextBlock status, ViewModels.DialogService dialogs)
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
            if (!RequireManager(dialogs)) return;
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
}
