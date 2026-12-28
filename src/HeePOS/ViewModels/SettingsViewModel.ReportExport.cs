using System.IO;
using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed partial class SettingsViewModel
{
    private void ChooseReportExportFolder()
    {
        if (!_dialogs.RequireOwner()) return;
        var initial = Directory.Exists(ReportExportFolder) ? ReportExportFolder : "";
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pilih folder tujuan ekspor laporan",
            InitialDirectory = initial
        };
        if (dialog.ShowDialog() != true) return;
        ReportExportFolder = dialog.FolderName;
        ReportExportStatus = "Folder ekspor laporan dipilih. Klik Simpan Pengaturan Ekspor.";
    }

    private void SaveReportExportConfiguration()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            SaveReportExportSettings();
            Status = "Pengaturan ekspor laporan disimpan.";
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Laporan Otomatis"); }
    }

    private void SaveReportExportSettings()
    {
        var folder = ReportExportFolder.Trim();
        if (ReportExportEnabled && folder.Length == 0)
            throw new InvalidOperationException("Folder tujuan ekspor laporan wajib diisi bila ekspor otomatis diaktifkan.");
        var interval = ReportExportSchedule.ParseInterval(ReportExportIntervalMinutes.Trim());
        var days = ReportExportSchedule.ParseDays(ReportExportDays.Trim());
        var keepDays = ReportExportSchedule.ParseKeepDays(ReportExportKeepDays.Trim());
        _settings.SetMany([
            (ScheduledReportExportService.EnabledSetting, ReportExportEnabled),
            (ScheduledReportExportService.FolderSetting, folder),
            (ScheduledReportExportService.IntervalSetting, interval),
            (ScheduledReportExportService.DaysSetting, days),
            (ScheduledReportExportService.PdfSetting, ReportExportPdf),
            (ScheduledReportExportService.KeepDaysSetting, keepDays)
        ], "Pengaturan ekspor laporan otomatis diperbarui");
        ReportExportEnabled = _settings.GetBool(ScheduledReportExportService.EnabledSetting, false);
        ReportExportFolder = _settings.Get(ScheduledReportExportService.FolderSetting, "");
        ReportExportIntervalMinutes = interval.ToString();
        ReportExportDays = days.ToString();
        ReportExportPdf = !bool.TryParse(_settings.Get(ScheduledReportExportService.PdfSetting, "true"), out var savedPdf) || savedPdf;
        ReportExportKeepDays = keepDays.ToString();
        ReportExportStatus = ScheduledReportExportService.StatusText(_settings);
    }

    private void ExportReportNow()
    {
        if (!_dialogs.RequireOwner()) return;
        try
        {
            if (ReportExportFolder.Trim().Length == 0)
                throw new InvalidOperationException("Folder tujuan ekspor laporan belum diatur.");
            SaveReportExportSettings();
            var service = new ScheduledReportExportService(_settings);
            var result = BackgroundOperationWindow.Run(AppWindows.Owner, "Ekspor Laporan",
                (progress, _) =>
                {
                    progress.Report(new OperationProgress("Mengekspor laporan penjualan ke Excel..."));
                    return service.ExportNow();
                }, allowCancellation: false);
            if (result.Success) _dialogs.Info(result.Message, "Ekspor Laporan");
            else _dialogs.Error(result.Message, "Ekspor Laporan");
            ReportExportStatus = ScheduledReportExportService.StatusText(_settings);
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Ekspor Laporan"); }
    }
}
