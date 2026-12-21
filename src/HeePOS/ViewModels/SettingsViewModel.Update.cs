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
    private void ChooseUpdateFolder()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pilih folder sumber pembaruan",
            InitialDirectory = Directory.Exists(UpdateSource) ? UpdateSource : ""
        };
        if (dialog.ShowDialog() != true) return;

        UpdateSource = dialog.FolderName;
        Status = "Folder pembaruan disimpan.";
    }

    private void PersistUpdateSettings()
    {
        var source = UpdateSource.Trim();
        if (source == _settings.UpdateSourceFolder && UpdateAutoCheck == _settings.UpdateAutoCheck) return;
        try
        {
            _settings.SetMany([("update.source", source), ("update.auto_check", UpdateAutoCheck)],
                "Pengaturan pembaruan diperbarui");
        }
        catch (Exception ex)
        {
            AppLog.Error("settings.update", "Gagal menyimpan pengaturan pembaruan", ex);
            Status = "Gagal menyimpan pengaturan pembaruan: " + ex.Message;
        }
    }

    private void CheckUpdate()
    {
        if (!_dialogs.RequireOwner()) return;
        PersistUpdateSettings();

        var result = _update.Check(UpdateSource);
        _lastUpdate = result;
        UpdateAvailable = result.Available;
        UpdateNewVersion = result.NewVersion;
        UpdateNotes = result.Notes;
        UpdateStatus = result.Message;
        if (result.Success)
            _settings.UpdateLastCheck = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        if (!result.Success)
        {
            _dialogs.Error(result.Message, "Periksa Pembaruan");
            return;
        }

        if (!result.Available)
        {
            _dialogs.Info(result.Message, "Periksa Pembaruan");
            return;
        }

        var size = result.PackageSize > 0 ? BackupService.FormatSize(result.PackageSize) : "-";
        _dialogs.Info(
            $"{result.Message}\n\nVersi terpasang: {AppInfo.Version}\n" +
            $"Versi baru: {result.NewVersion}\nUkuran paket: {size}\n\n" +
            "Buat backup data, lalu klik \"Pasang Pembaruan\".",
            "Pembaruan Tersedia");
    }

    private void InstallUpdate()
    {
        if (!_dialogs.RequireOwner()) return;
        if (_lastUpdate is null || !_lastUpdate.Available) return;
        if (!_dialogs.Confirm(
                $"Pasang pembaruan {_lastUpdate.NewVersion}?\n\n" +
                "Aplikasi akan ditutup, installer dijalankan senyap, lalu aplikasi dibuka kembali. " +
                "Pastikan data sudah dibackup dan jangan mematikan komputer saat proses berlangsung.",
                "Pasang Pembaruan")) return;

        try
        {
            _update.Apply(_lastUpdate);
            _dialogs.Info("Installer pembaruan sedang dijalankan. Aplikasi akan ditutup dan dibuka kembali otomatis.",
                "Pasang Pembaruan");
            App.SkipClosePrompt = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _dialogs.Error("Gagal memasang pembaruan: " + ex.Message, "Pasang Pembaruan");
        }
    }
}
