using System;
using System.IO;
using ClosedXML.Excel;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class TextReportExcelTests
{
    private sealed class ImmediateProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }

    [Fact]
    public void Writes_title_and_splits_lines_into_columns_without_formulas()
    {
        var dir = Directory.CreateTempSubdirectory("heepos-xl-").FullName;
        try
        {
            var path = Path.Combine(dir, "r.xlsx");
            TextReportExcel.Write(path, "LAPORAN: UJI/1", "Header\n\nA1 \u00B7 Budi\nUtang Rp5.000 \u00B7 =1+1");
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            Assert.Equal("LAPORAN UJI1", ws.Name);
            Assert.Equal("LAPORAN: UJI/1", ws.Cell(1, 1).GetString());
            Assert.Equal("Header", ws.Cell(3, 1).GetString());
            Assert.Equal("A1", ws.Cell(5, 1).GetString());
            Assert.Equal("Budi", ws.Cell(5, 2).GetString());
            Assert.False(ws.Cell(6, 2).HasFormula);
            Assert.Empty(Directory.GetFiles(dir, ".heepos-text-*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Cancellation_before_start_and_before_publication_keeps_existing_file_and_removes_staging()
    {
        var dir = Directory.CreateTempSubdirectory("heepos-xl-cancel-").FullName;
        try
        {
            var path = Path.Combine(dir, "r.xlsx");
            File.WriteAllText(path, "original report");

            using (var canceled = new CancellationTokenSource())
            {
                canceled.Cancel();
                Assert.Throws<OperationCanceledException>(() =>
                    TextReportExcel.Write(path, "LAPORAN UJI", "A1 \u00B7 Budi", canceled.Token));
            }
            Assert.Equal("original report", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, ".heepos-text-*"));

            using (var canceled = new CancellationTokenSource())
            {
                var progress = new ImmediateProgress(update =>
                {
                    if (update.Percent == 99) canceled.Cancel();
                });
                Assert.Throws<OperationCanceledException>(() =>
                    TextReportExcel.Write(path, "LAPORAN UJI", "A1 \u00B7 Budi", canceled.Token, progress));
            }
            Assert.Equal("original report", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, ".heepos-text-*"));

            var percentages = new System.Collections.Generic.List<int>();
            TextReportExcel.Write(path, "LAPORAN UJI", "Header\nA1 \u00B7 Budi",
                progress: new ImmediateProgress(update =>
                {
                    if (update.Percent.HasValue) percentages.Add(update.Percent.Value);
                }));
            using var workbook = new XLWorkbook(path);
            Assert.Equal("Budi", workbook.Worksheet(1).Cell(4, 2).GetString());
            Assert.NotEmpty(percentages);
            Assert.Equal(percentages.OrderBy(value => value), percentages);
            Assert.Equal(99, percentages[^1]);
        }
        finally { Directory.Delete(dir, true); }
    }
}
