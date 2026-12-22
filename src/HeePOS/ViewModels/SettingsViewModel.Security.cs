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
    private void EnablePin()
    {
        var dialog = new PinSetupWindow(_auth, _auth.HasPendingSupportRecovery) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN dan authenticator aktif. Simpan aplikasi authenticator di ponsel Anda.",
                "Keamanan");
        }
    }

    private void SaveIdleLock()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!IdleLockPolicy.TryParse(IdleLockMinutes, out var minutes))
        {
            _dialogs.Error($"Isi batas 0 (nonaktif) sampai {IdleLockPolicy.MaximumMinutes} menit.", "Kunci Otomatis");
            return;
        }
        try
        {
            _settings.Set(IdleLockPolicy.SettingKey, (long)minutes);
            IdleLockMinutes = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Status = minutes == 0
                ? "Kunci otomatis dinonaktifkan."
                : $"Sesi operator dikunci otomatis setelah {minutes} menit tanpa aktivitas.";
            _dialogs.Info(Status, "Kunci Otomatis");
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Kunci Otomatis");
        }
    }

    private void DisablePin()
    {
        if (!_dialogs.RequireOwner()) return;
        if (!_dialogs.Confirm("Nonaktifkan PIN? Tindakan sensitif tidak akan meminta PIN lagi.", "Keamanan"))
            return;
        _auth.DisablePin();
        Refresh();
        Status = "PIN dinonaktifkan.";
    }

    private void ResetPinTotp()
    {
        var dialog = new TotpResetWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN berhasil direset menggunakan authenticator.", "Keamanan");
        }
    }

    private void SupportReset()
    {
        if (_auth.HasPendingSupportRecovery) { EnablePin(); return; }
        var dialog = new SupportResetWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() != true) return;

        var setup = new PinSetupWindow(_auth, _auth.HasPendingSupportRecovery) { Owner = AppWindows.Owner };
        if (setup.ShowDialog() == true)
        {
            Refresh();
            _dialogs.Info("PIN baru dan authenticator baru berhasil didaftarkan.", "Bantuan Reset");
        }
        else
        {
            Refresh();
            _dialogs.Info("Pemulihan belum selesai. Gunakan Lanjutkan Pemulihan PIN di Pengaturan; " +
                          "setup dapat dilanjutkan setelah aplikasi dibuka ulang selama token belum kedaluwarsa.", "Bantuan Reset");
        }
    }

    private void ChangeTotp()
    {
        if (!_dialogs.RequireOwner()) return;
        var dialog = new TotpEnrollWindow(_auth) { Owner = AppWindows.Owner };
        if (dialog.ShowDialog() == true && dialog.ResultSecret is not null && dialog.ResultCode is not null)
        {
            try
            {
                _auth.ChangeTotp(dialog.ResultSecret, dialog.ResultCode);
                Refresh();
                _dialogs.Info("Authenticator berhasil diganti.", "Keamanan");
            }
            catch (Exception ex)
            {
                _dialogs.Error(ex.Message, "Keamanan");
            }
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Folder Data");
        }
    }

    private void RefreshAuditLogs()
    {
        AuditLogs.Clear();
        foreach (var entry in _settings.GetAuditLogs(500)) AuditLogs.Add(entry);
    }

    private void CheckDatabase()
    {
        var result = Db.CheckIntegrity();
        DatabaseCheckStatus = result.Message;
        if (result.Ok)
        {
            _dialogs.Info(result.Message, "Periksa Database");
        }
        else
        {
            _dialogs.Error(result.Message +
                "\n\nSegera buat backup, lalu pulihkan dari backup terakhir yang valid. " +
                "Jangan menambah transaksi baru sebelum data dipulihkan.", "Periksa Database");
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(AppLog.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", AppLog.Folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Folder Log");
        }
    }
}
