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

    private void SaveUpdateSettings()
    {
        if (!_dialogs.RequireOwner()) return;
        PersistUpdateSettings();
        Status = "Pengaturan pembaruan disimpan.";
    }

    private void PersistUpdateSettings()
    {
        var source = UpdateSource.Trim();
        var repository = UpdateGitHubRepository.Trim();
        var mode = UpdateUseGitHub ? UpdateService.ModeGitHub : UpdateService.ModeFolder;
        if (source == _settings.UpdateSourceFolder && repository == _settings.UpdateGitHubRepository &&
            mode == _settings.UpdateMode && UpdateAutoCheck == _settings.UpdateAutoCheck) return;
        try
        {
            _settings.SetMany([("update.source", source), ("update.auto_check", UpdateAutoCheck),
                ("update.mode", mode), ("update.github_repo", repository)],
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

        UpdateCheckResult result;
        try
        {
            if (UpdateUseGitHub)
            {
                var repository = UpdateGitHubRepository.Trim();
                result = BackgroundOperationWindow.Run(AppWindows.Owner, "Memeriksa Pembaruan",
                    (progress, cancellation) =>
                    {
                        progress.Report(new OperationProgress("Menghubungi GitHub Releases..."));
                        return _update.CheckGitHub(repository, cancellation);
                    });
            }
            else
            {
                result = _update.Check(UpdateSource);
            }
        }
        catch (OperationCanceledException)
        {
            UpdateStatus = "Pemeriksaan pembaruan dibatalkan.";
            return;
        }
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
            var package = _lastUpdate;
            if (_lastUpdate.RequiresDownload)
            {
                package = BackgroundOperationWindow.Run(AppWindows.Owner, "Mengunduh Pembaruan",
                    (progress, cancellation) => _update.DownloadPackage(_lastUpdate, progress, cancellation));
            }
            _update.Apply(package);
            _dialogs.Info("Installer pembaruan sedang dijalankan. Aplikasi akan ditutup dan dibuka kembali otomatis.",
                "Pasang Pembaruan");
            App.SkipClosePrompt = true;
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            UpdateStatus = "Unduhan pembaruan dibatalkan.";
        }
        catch (Exception ex)
        {
            _dialogs.Error("Gagal memasang pembaruan: " + ex.Message, "Pasang Pembaruan");
        }
    }
}
