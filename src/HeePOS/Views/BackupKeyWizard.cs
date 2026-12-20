using HeePOS.Infrastructure;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using HeePOS.Data;
using HeePOS.Services;

namespace HeePOS.Views;

/// <summary>Step-by-step prompt that walks the owner through exporting backup.key.</summary>
internal static class BackupKeyWizard
{
    /// <summary>
    /// Shows the wizard. <paramref name="authorize"/> re-checks the owner (PIN) right
    /// before the key is written. Returns true when an export completed.
    /// </summary>
    internal static bool Run(Window? owner, SettingsRepository settings, Func<bool> authorize)
    {
        var dialog = new TradingDialog("Amankan Kunci Backup", 560, 520) { Owner = owner };
        dialog.Hint("Data toko dienkripsi dengan sebuah kunci (backup.key). Jika komputer rusak atau hilang " +
                    "dan kunci tidak ada di tempat lain, SEMUA data dan backup tidak dapat dibuka lagi.");
        dialog.Hint("Langkah 1 — Colokkan flashdisk atau siapkan folder di komputer/penyimpanan lain.\n" +
                    "Langkah 2 — Tekan \"Pilih Lokasi & Ekspor\" lalu simpan backup.key di sana.\n" +
                    "Langkah 3 — Simpan flashdisk di tempat aman, terpisah dari komputer kasir. " +
                    "Jangan kirim lewat chat atau email yang dapat dibaca orang lain.");
        dialog.Hint("Anda akan diingatkan setiap membuka aplikasi sampai kunci diekspor. " +
                    "Ekspor ulang dari Pengaturan → Backup kapan saja.");

        var done = false;
        dialog.Action("Nanti", () => dialog.DialogResult = false);
        dialog.Action("Pilih Lokasi & Ekspor", () =>
        {
            if (!authorize()) return;
            var picker = new SaveFileDialog
            {
                Title = "Simpan backup.key",
                FileName = "backup.key",
                Filter = "Kunci backup (backup.key)|backup.key|Semua file (*.*)|*.*"
            };
            if (picker.ShowDialog(dialog) != true) return;

            var sameDrive = BackupKeyExport.Export(picker.FileName, settings);
            done = true;
            var message = "Kunci backup disimpan dan salinannya sudah diverifikasi:\n" + picker.FileName +
                          "\n\nSimpan di tempat aman, terpisah dari komputer kasir.";
            if (sameDrive)
                message += "\n\nPERHATIAN: lokasi ini berada di drive yang sama dengan data HeePOS. " +
                           "Jika drive rusak, salinan ini ikut hilang. Salin juga ke flashdisk atau komputer lain.";
            AppMessageBox.Show(dialog, message, "Kunci Backup", MessageBoxButton.OK,
                sameDrive ? MessageBoxImage.Warning : MessageBoxImage.Information);
            dialog.DialogResult = true;
        });
        dialog.ShowDialog();
        return done;
    }
}
