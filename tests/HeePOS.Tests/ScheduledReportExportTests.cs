using System.IO;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ScheduledReportExportTests
{
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now;
        public FakeClock(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static readonly string[] Keys =
    [
        ScheduledReportExportService.EnabledSetting, ScheduledReportExportService.FolderSetting,
        ScheduledReportExportService.IntervalSetting, ScheduledReportExportService.DaysSetting,
        ScheduledReportExportService.LastUtcSetting, ScheduledReportExportService.LastFolderSetting,
        ScheduledReportExportService.LastFileSetting, ScheduledReportExportService.PdfSetting,
        ScheduledReportExportService.KeepDaysSetting
    ];

    private static Dictionary<string, string> Save(SettingsRepository settings)
        => Keys.ToDictionary(key => key, key => settings.Get(key, ""));

    private static void Restore(SettingsRepository settings, Dictionary<string, string> originals)
    {
        foreach (var key in Keys)
            settings.Set(key, originals[key]);
    }

    [Fact]
    public void Scheduled_export_writes_workbook_ending_yesterday_and_respects_interval()
    {
        var settings = new SettingsRepository();
        var original = Save(settings);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-report-export-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(temp, "laporan");
        Directory.CreateDirectory(folder);
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
        try
        {
            var oldReport = Path.Combine(folder, "Laporan-20260101-20260107.xlsx");
            var oldPdf = Path.Combine(folder, "Laporan-20260101-20260107.pdf");
            var oldUserFile = Path.Combine(folder, "catatan-penting.txt");
            foreach (var file in new[] { oldReport, oldPdf, oldUserFile }) File.WriteAllText(file, "lama");
            foreach (var file in new[] { oldReport, oldPdf, oldUserFile })
                File.SetLastWriteTimeUtc(file, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            settings.SetMany([
                (ScheduledReportExportService.EnabledSetting, true),
                (ScheduledReportExportService.FolderSetting, folder),
                (ScheduledReportExportService.IntervalSetting, 60),
                (ScheduledReportExportService.DaysSetting, 1),
                (ScheduledReportExportService.PdfSetting, true),
                (ScheduledReportExportService.KeepDaysSetting, 30),
                (ScheduledReportExportService.LastUtcSetting, ""),
                (ScheduledReportExportService.LastFolderSetting, ""),
                (ScheduledReportExportService.LastFileSetting, "")
            ], "uji ekspor laporan");
            var service = new ScheduledReportExportService(settings, clock);

            var first = service.RunIfNeeded();
            Assert.True(first.Performed, first.Message);
            Assert.True(first.Success, first.Message);
            Assert.Equal(new DateTime(2026, 12, 27), first.PeriodFrom);
            Assert.Equal(new DateTime(2026, 12, 27), first.PeriodTo);
            Assert.Equal(Path.Combine(folder, "Laporan-20261227-20261227.xlsx"), first.FilePath);
            Assert.True(File.Exists(first.FilePath));
            var firstPdf = Path.ChangeExtension(first.FilePath, ".pdf");
            Assert.True(File.Exists(firstPdf));
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(firstPdf).AsSpan(0, 4)));
            Assert.Contains("Laporan-20261227-20261227.pdf", first.Message);
            Assert.False(File.Exists(oldReport));
            Assert.False(File.Exists(oldPdf));
            Assert.True(File.Exists(oldUserFile));
            using (var workbook = new XLWorkbook(first.FilePath))
            {
                Assert.True(workbook.Worksheets.Contains("Ringkasan"));
                Assert.True(workbook.Worksheets.Contains("Harian"));
                Assert.True(workbook.Worksheets.Contains("Produk Terlaris"));
                Assert.True(workbook.Worksheets.Contains("Pembayaran"));
                Assert.Equal("LAPORAN PENJUALAN", workbook.Worksheet("Ringkasan").Cell(1, 1).GetString());
            }
            Assert.Equal(clock.GetUtcNow().ToString("O"), settings.Get(ScheduledReportExportService.LastUtcSetting));
            var status = ScheduledReportExportService.StatusText(settings);
            Assert.Contains("Ekspor otomatis aktif", status);
            Assert.Contains("Laporan-20261227-20261227.xlsx", status);

            var notDue = service.RunIfNeeded();
            Assert.False(notDue.Performed);
            Assert.True(notDue.Success);

            clock.Advance(TimeSpan.FromMinutes(61));
            settings.Set(ScheduledReportExportService.DaysSetting, 7);
            var rolling = service.RunIfNeeded();
            Assert.True(rolling.Performed && rolling.Success, rolling.Message);
            Assert.Equal(new DateTime(2026, 12, 21), rolling.PeriodFrom);
            Assert.Equal(new DateTime(2026, 12, 27), rolling.PeriodTo);
            Assert.True(File.Exists(Path.Combine(folder, "Laporan-20261221-20261227.xlsx")));
        }
        finally
        {
            Restore(settings, original);
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Invalid_target_and_validation_errors_are_reported_without_success_timestamp()
    {
        var settings = new SettingsRepository();
        var original = Save(settings);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-report-export-bad-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var fileAsFolder = Path.Combine(temp, "bukan-folder.txt");
        File.WriteAllText(fileAsFolder, "x");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
        try
        {
            settings.SetMany([
                (ScheduledReportExportService.EnabledSetting, true),
                (ScheduledReportExportService.FolderSetting, fileAsFolder),
                (ScheduledReportExportService.IntervalSetting, 60),
                (ScheduledReportExportService.DaysSetting, 1),
                (ScheduledReportExportService.PdfSetting, false),
                (ScheduledReportExportService.KeepDaysSetting, 30),
                (ScheduledReportExportService.LastUtcSetting, ""),
                (ScheduledReportExportService.LastFolderSetting, ""),
                (ScheduledReportExportService.LastFileSetting, "")
            ], "uji ekspor gagal");
            var failed = new ScheduledReportExportService(settings, clock).RunIfNeeded();
            Assert.True(failed.Performed);
            Assert.False(failed.Success);
            Assert.True(failed.Warning);
            Assert.Contains("gagal", failed.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("", settings.Get(ScheduledReportExportService.LastUtcSetting));
            Assert.Contains("Belum pernah diekspor", ScheduledReportExportService.StatusText(settings));

            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseInterval("14"));
            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseInterval("10081"));
            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseDays("0"));
            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseDays("366"));
            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseKeepDays("-1"));
            Assert.Throws<InvalidOperationException>(() => ReportExportSchedule.ParseKeepDays("3651"));

            settings.SetMany([
                (ScheduledReportExportService.EnabledSetting, false),
                (ScheduledReportExportService.FolderSetting, temp),
                (ScheduledReportExportService.PdfSetting, false),
                (ScheduledReportExportService.KeepDaysSetting, 0),
                (ScheduledReportExportService.LastUtcSetting, "")
            ], "uji ekspor manual");
            Assert.False(new ScheduledReportExportService(settings, clock).RunIfNeeded().Performed);
            var manual = new ScheduledReportExportService(settings, clock).ExportNow();
            Assert.True(manual.Success, manual.Message);
            Assert.True(File.Exists(manual.FilePath));
            Assert.False(File.Exists(Path.ChangeExtension(manual.FilePath, ".pdf")));
            Assert.Contains("nonaktif", ScheduledReportExportService.StatusText(settings));
        }
        finally
        {
            Restore(settings, original);
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}
