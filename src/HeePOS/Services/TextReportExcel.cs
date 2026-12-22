using System.IO;
using ClosedXML.Excel;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>Menyimpan laporan teks (laporan operasional) ke Excel: satu baris per baris teks, dipecah per kolom.</summary>
public static class TextReportExcel
{
    private const string ColumnSeparator = " \u00B7 ";

    public static void Write(string path, string title, string body, CancellationToken cancellationToken = default,
        IProgress<OperationProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(path);
        var staging = Path.Combine(Path.GetDirectoryName(target)!, ".heepos-text-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            var lines = body.Replace("\r\n", "\n").Split('\n');
            progress?.Report(new OperationProgress("Menyiapkan workbook laporan...", 0));
            cancellationToken.ThrowIfCancellationRequested();
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.AddWorksheet(SheetName(title));
                sheet.Cell(1, 1).Value = title;
                sheet.Cell(1, 1).Style.Font.Bold = true;
                sheet.Cell(1, 1).Style.Font.FontSize = 14;
                var row = 3;
                for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
                {
                    if ((lineIndex & 31) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var percent = lines.Length == 0 ? 5 : 5 + (int)((long)lineIndex * 80 / lines.Length);
                        progress?.Report(new OperationProgress("Menulis laporan...", Math.Min(85, percent)));
                    }
                    var raw = lines[lineIndex];
                    if (raw.Length > 0)
                    {
                        var parts = raw.Split(ColumnSeparator);
                        for (var i = 0; i < parts.Length; i++)
                            sheet.Cell(row, i + 1).SetValue(Safe(parts[i]));
                    }
                    row++;
                }
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress("Menulis file Excel...", 90));
                sheet.Columns().AdjustToContents(1, 3, 20, 60);
                cancellationToken.ThrowIfCancellationRequested();
                workbook.SaveAs(staging);
            }
            progress?.Report(new OperationProgress("Menyelesaikan ekspor...", 99));
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(target)) File.Replace(staging, target, null);
            else File.Move(staging, target);
        }
        finally
        {
            try { if (File.Exists(staging)) File.Delete(staging); }
            catch (Exception ex) { AppLog.Error("report", "File ekspor teks sementara gagal dibersihkan", ex); }
        }
    }

    // Cegah sel diperlakukan sebagai rumus saat dibuka di Excel.
    private static string Safe(string value) => value.Length > 0 && value[0] is '=' or '+' or '@' or '-' && !decimal.TryParse(value, out _) ? "'" + value : value;

    private static string SheetName(string title)
    {
        var name = new string(title.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
        return name.Length == 0 ? "Laporan" : name[..Math.Min(31, name.Length)];
    }
}
