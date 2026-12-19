using System.IO;
using ClosedXML.Excel;

namespace HeePOS.Services;

/// <summary>Menyimpan laporan teks (laporan operasional) ke Excel: satu baris per baris teks, dipecah di " · ".</summary>
public static class TextReportExcel
{
    public static void Write(string path, string title, string body)
    {
        var target = Path.GetFullPath(path);
        var staging = Path.Combine(Path.GetDirectoryName(target)!, ".heepos-text-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.AddWorksheet(SheetName(title));
                sheet.Cell(1, 1).Value = title;
                sheet.Cell(1, 1).Style.Font.Bold = true;
                sheet.Cell(1, 1).Style.Font.FontSize = 14;
                var row = 3;
                foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
                {
                    if (raw.Length > 0)
                    {
                        var parts = raw.Split(" · ");
                        for (var i = 0; i < parts.Length; i++)
                            sheet.Cell(row, i + 1).SetValue(Safe(parts[i]));
                    }
                    row++;
                }
                sheet.Columns().AdjustToContents(1, 3, 20, 60);
                workbook.SaveAs(staging);
            }
            if (File.Exists(target)) File.Replace(staging, target, null);
            else File.Move(staging, target);
        }
        finally
        {
            try { if (File.Exists(staging)) File.Delete(staging); } catch (IOException) { }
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
