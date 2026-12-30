using System.Text.Json;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed partial class SettingsViewModel
{
    private void ChooseBackupFolder()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pilih folder backup",
            InitialDirectory = Directory.Exists(BackupFolder) ? BackupFolder : AppPaths.DefaultBackupFolder
        };
        if (dialog.ShowDialog() != true) return;

        _settings.BackupFolder = dialog.FolderName;
        BackupFolder = dialog.FolderName;
        UpdateBackupUsage();
        Status = "Folder backup disimpan.";
    }

    private void BackupNow()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            SaveBackupSettings();
            var result = BackgroundOperationWindow.Run(AppWindows.Owner, "Backup Data",
                (progress, _) =>
                {
                    progress.Report(new OperationProgress("Membuat dan memvalidasi backup..."));
                    return _backup.BackupNow();
                }, allowCancellation: false);
            if (result.Success)
                _dialogs.Info(result.Message, "Backup");
            else
                _dialogs.Error(result.Message, "Backup");
            UpdateBackupUsage();
            OnPropertyChanged(nameof(BackupDestinationStatus));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Backup"); }
    }

    private void Restore()
    {
        if (!_dialogs.RequireOwner()) return;
        var temporaryKeys = new List<string>();
        try
        {
            var path = _dialogs.PickFile(
                "Backup database (*.db)|*.db|Semua file (*.*)|*.*",
                "Pulihkan Data dari Backup");
            if (path is null) return;

            string? keyPath = null;
            if (BackupCrypto.IsEncrypted(path) && !BackupCrypto.HasKey)
            {
                var selectedKey = _dialogs.PickFile(
                    "Kunci backup (backup.key)|backup.key|Kunci terenkripsi (*.key)|*.key|Semua file (*.*)|*.*",
                    "Pilih Kunci Backup");
                if (selectedKey is null)
                {
                    _dialogs.Info("Backup ini terenkripsi. Pilih file backup.key dari komputer asal, " +
                        "atau salin file tersebut ke folder data HeePOS.", "Kunci Backup Diperlukan");
                    return;
                }
                keyPath = PrepareRestoreKey(selectedKey, temporaryKeys);
                if (keyPath is null) return;
            }
            if (keyPath is not null && !BackupCrypto.IsValidKeyFile(keyPath))
            {
                _dialogs.Error("File kunci backup tidak valid. Pilih file backup.key yang benar.", "Kunci Backup");
                return;
            }

            var validation = _restore.Validate(path, keyPath);
            if (!validation.IsValid && BackupCrypto.IsEncrypted(path) && BackupCrypto.HasKey)
            {
                // The local key belongs to this PC; let the operator pick the source key.
                var chosen = _dialogs.PickFile(
                    "Kunci backup (backup.key)|backup.key|Kunci terenkripsi (*.key)|*.key|Semua file (*.*)|*.*",
                    "Pilih Kunci Backup Asal");
                if (chosen is not null)
                {
                    keyPath = PrepareRestoreKey(chosen, temporaryKeys);
                    if (keyPath is null) return;
                    if (!BackupCrypto.IsValidKeyFile(keyPath))
                    {
                        _dialogs.Error("File kunci backup tidak valid. Pilih file backup.key yang benar.", "Kunci Backup");
                        return;
                    }
                    validation = _restore.Validate(path, keyPath);
                }
            }
            if (!validation.IsValid)
            {
                _dialogs.Error(validation.Message, "Backup Tidak Valid");
                return;
            }

            var lastSale = validation.LastSale?.ToString("dd/MM/yyyy HH:mm") ?? "-";
            var message =
                $"Toko: {validation.StoreName}\n" +
                $"Produk: {validation.ProductCount:N0}\n" +
                $"Transaksi: {validation.SaleCount:N0}\n" +
                $"Transaksi terakhir: {lastSale}\n" +
                $"Skema data: {validation.SchemaVersion}\n\n" +
                "Data yang ada sekarang akan dicadangkan otomatis, lalu diganti dengan data dari backup. " +
                "Aplikasi akan ditutup setelah pemulihan.\n\nLanjutkan?";

            if (!_dialogs.Confirm(message, "Pulihkan Data")) return;

            var result = _restore.Restore(path, stopDatabaseAccess: true, keyPath);
            if (!result.Success)
            {
                _dialogs.Error(result.Message, "Pemulihan Gagal");
                return;
            }

            var info = result.Message + "\n\n";
            if (result.BackupFolder.Length > 0)
                info += "Data lama dicadangkan di:\n" + result.BackupFolder + "\n\n";
            info += "Aplikasi akan ditutup. Buka kembali untuk memakai data hasil pemulihan.";
            _dialogs.Info(info, "Pemulihan Berhasil");
            App.SkipClosePrompt = true;
            Application.Current.Shutdown();
        }
        finally
        {
            foreach (var temp in temporaryKeys)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
        }
    }

    private string? PrepareRestoreKey(string selectedPath, List<string> temporaryKeys)
    {
        if (!BackupKeyExport.IsEncryptedKeyFile(selectedPath)) return selectedPath;
        var password = _dialogs.AskSecret("Kunci Backup Terenkripsi",
            "Masukkan kata sandi untuk membuka file kunci backup terenkripsi.");
        if (string.IsNullOrEmpty(password))
        {
            _dialogs.Info("Kata sandi diperlukan untuk membuka kunci backup terenkripsi. Restore dibatalkan.", "Kunci Backup");
            return null;
        }
        try
        {
            var temp = BackupKeyExport.DecryptToTemporaryFile(selectedPath, password);
            temporaryKeys.Add(temp);
            return temp;
        }
        catch (InvalidOperationException ex)
        {
            _dialogs.Error(ex.Message, "Kunci Backup");
            return null;
        }
    }

    private void EncryptLegacyBackups()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Enkripsi backup lama dan backup pra-migrasi yang masih plaintext? " +
                "Setiap file divalidasi sebelum dan sesudah diganti; file tidak valid tidak diubah.",
                "Enkripsi Backup Lama"))
            return;
        try
        {
            var result = _backup.EncryptLegacyBackups();
            _dialogs.Info(result.Message, "Enkripsi Backup Lama");
            UpdateBackupUsage();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Enkripsi Backup Lama"); }
    }

    private void ExportPlaintext()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Ekspor database TANPA enkripsi (skema 11) untuk rollback ke HeePOS 1.2.7?\n\n" +
                "File hasil ekspor tidak terenkripsi. Simpan di tempat aman dan hapus setelah digunakan.",
                "Ekspor Database Plaintext"))
            return;
        var path = _dialogs.SaveFile("SQLite database (*.db)|*.db",
            $"pos-plaintext-{DateTime.Today:yyyyMMdd}.db", "Ekspor Database Plaintext");
        if (path is null) return;
        try
        {
            Db.ExportPlaintextDatabase(path, schemaVersion: 11);
            _dialogs.Info("Database plaintext skema 11 disimpan:\n" + path +
                "\n\nFile ini dapat dibuka oleh HeePOS 1.2.7. Jaga kerahasiaannya.",
                "Ekspor Database Plaintext");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Database Plaintext"); }
    }

    public string BackupKeyStatus => BackupKeyExport.StatusText(_settings);

    private void ExportBackupKey()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (!BackupCrypto.HasKey)
            {
                _dialogs.Info("Kunci backup belum dibuat. Lakukan backup pertama terlebih dahulu.",
                    "Ekspor Kunci Backup");
                return;
            }
            var target = _dialogs.SaveFile(
                "Kunci backup (backup.key)|backup.key|Semua file (*.*)|*.*",
                "backup.key", "Ekspor Kunci Backup");
            if (target is null) return;
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(BackupCrypto.KeyPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                _dialogs.Info("Pilih lokasi lain agar kunci asli tidak tertimpa.", "Ekspor Kunci Backup");
                return;
            }
            var sameDrive = BackupKeyExport.Export(target, _settings);
            _dialogs.Info("Kunci backup disimpan dan salinannya sudah diverifikasi. Jaga kerahasiaan file ini karena bersama backup " +
                "file ini diperlukan untuk memulihkan data di komputer lain." +
                (sameDrive ? "\n\nPERHATIAN: lokasi ini satu drive dengan data HeePOS. Salin juga ke flashdisk atau komputer lain." : ""),
                "Ekspor Kunci Backup");
            OnPropertyChanged(nameof(BackupKeyStatus));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Kunci Backup"); }
    }

    private void ExportBackupKeyEncrypted()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (!BackupCrypto.HasKey)
            {
                _dialogs.Info("Kunci backup belum dibuat. Lakukan backup pertama terlebih dahulu.",
                    "Ekspor Kunci Backup Terenkripsi");
                return;
            }
            var password = _dialogs.AskNewSecret("Ekspor Kunci Backup Terenkripsi",
                "File kunci backup akan dienkripsi dengan kata sandi ini (PBKDF2-SHA256 + AES-256-GCM). " +
                "Simpan kata sandi terpisah dari file kunci; tanpa kata sandi file tidak dapat dibuka.");
            if (password is null) return;
            var target = _dialogs.SaveFile(
                "Kunci backup terenkripsi (*.key)|*.key|Semua file (*.*)|*.*",
                "backup.terkunci.key", "Ekspor Kunci Backup Terenkripsi");
            if (target is null) return;
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(BackupCrypto.KeyPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                _dialogs.Info("Pilih lokasi lain agar kunci asli tidak tertimpa.", "Ekspor Kunci Backup Terenkripsi");
                return;
            }
            var sameDrive = BackupKeyExport.ExportEncrypted(target, password, _settings);
            _dialogs.Info("Kunci backup diekspor dalam bentuk terenkripsi kata sandi dan sudah diverifikasi. " +
                "File ini dapat dibuka lewat Pulihkan Data di aplikasi (akan meminta kata sandi) atau " +
                "langsung di wizard installer pada halaman Kata Sandi Kunci Backup. " +
                "Simpan kata sandi terpisah dari file kunci." +
                (sameDrive ? "\n\nPERHATIAN: lokasi ini satu drive dengan data HeePOS. Salin juga ke flashdisk atau komputer lain." : ""),
                "Ekspor Kunci Backup Terenkripsi");
            OnPropertyChanged(nameof(BackupKeyStatus));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Kunci Backup Terenkripsi"); }
    }

    private void SaveBackupConfiguration()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            SaveBackupSettings(); UpdateBackupUsage();
            OnPropertyChanged(nameof(BackupDestinationStatus));
            Status = "Pengaturan backup disimpan.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Pengaturan Backup"); }
    }

    private void SaveBackupSettings()
    {
        if (string.IsNullOrWhiteSpace(BackupFolder))
            throw new InvalidOperationException("Folder backup wajib diisi.");
        if (!long.TryParse(BackupQuota, out var quota) || quota < 1 || quota > BackupService.MaxQuotaGb)
            throw new InvalidOperationException($"Kuota backup harus 1 sampai {BackupService.MaxQuotaGb} GB.");
        if (!int.TryParse(BackupRetentionDays, out var days) || days is < 1 or > 3650)
            throw new InvalidOperationException("Retensi backup harus 1 sampai 3650 hari.");
        if (!long.TryParse(BackupIntervalMinutes, out var interval) ||
            interval is < BackupSchedule.MinIntervalMinutes or > BackupSchedule.MaxIntervalMinutes)
            throw new InvalidOperationException("Interval backup harus 15 sampai 1440 menit.");
        if (!int.TryParse(OffsiteDays, out var offsiteDays) || offsiteDays is < 0 or > 365)
            throw new InvalidOperationException("Pengingat salin backup harus 0 (nonaktif) sampai 365 hari.");
        _settings.SetMany([("backup.offsite_days", offsiteDays), ("backup.folder", BackupFolder.Trim()), ("backup.interval_minutes", interval), ("backup.quota_gb", quota),
            ("backup.retention_enabled", BackupRetentionEnabled), ("backup.retention_days", days),
            ("backup.auto_copy", BackupAutoCopy),
            ("backup.auto_encrypt_legacy", AutoEncryptLegacy)],
            "Pengaturan backup diperbarui");
        BackupDestinationsService.SaveDestinations(_settings,
            BackupDestinationsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }

    public string LegacyBackupStatus
    {
        get => _legacyBackupStatus;
        private set
        {
            if (_legacyBackupStatus == value) return;
            _legacyBackupStatus = value;
            OnPropertyChanged();
        }
    }

    private void UpdateBackupUsage()
    {
        var usage = _backup.GetUsage();
        BackupUsage = $"{BackupService.FormatSize(usage.UsedBytes)} dari batas " +
                      $"{BackupService.FormatSize(usage.QuotaBytes)} ({usage.Percent:N0}%)";
        try
        {
            var legacy = _backup.CountLegacyPlaintextBackups();
            LegacyBackupStatus = legacy > 0
                ? $"{legacy:N0} backup lama belum terenkripsi. Klik Enkripsi Backup Lama."
                : "";
        }
        catch (Exception ex)
        {
            AppLog.Warning("backup", "Pemeriksaan backup lama gagal: " + ex.Message);
            LegacyBackupStatus = "";
        }
        OnPropertyChanged(nameof(BackupDestinationStatus));
    }
}
