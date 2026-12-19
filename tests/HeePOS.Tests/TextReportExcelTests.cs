using System;
using System.IO;
using ClosedXML.Excel;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class TextReportExcelTests
{
    [Fact]
    public void Writes_title_and_splits_lines_into_columns_without_formulas()
    {
        var dir = Directory.CreateTempSubdirectory("heepos-xl-").FullName;
        try
        {
            var path = Path.Combine(dir, "r.xlsx");
            TextReportExcel.Write(path, "LAPORAN: UJI/1", "Header\n\nA1 · Budi\nUtang Rp5.000 · =1+1");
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
}
