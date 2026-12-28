using System.IO;
using HeePOS.Infrastructure;
using ClosedXML.Excel;
using HeePOS.Models;

namespace HeePOS.Services;

public static class ReportExcelExporter
{
    public static void Export(string path, string storeName, DateTime from, DateTime to,
        ReportSummary summary, IEnumerable<DailyPoint> daily, IEnumerable<TopProduct> topProducts,
        IEnumerable<PaymentBreakdown> payments, CancellationToken cancellationToken = default,
        IProgress<OperationProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(path);
        var staging = Path.Combine(Path.GetDirectoryName(target)!, ".heepos-report-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            WriteWorkbook(staging, storeName, from, to, summary, daily, topProducts, payments, cancellationToken, progress);
            progress?.Report(new OperationProgress("Menyelesaikan ekspor...", 99));
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(target)) File.Replace(staging, target, null);
            else File.Move(staging, target);
        }
        finally
        {
            try { if (File.Exists(staging)) File.Delete(staging); }
            catch (Exception ex) { AppLog.Error("report", "File ekspor sementara gagal dibersihkan", ex); }
        }
    }

    private static void WriteWorkbook(string path, string storeName, DateTime from, DateTime to,
        ReportSummary summary, IEnumerable<DailyPoint> daily, IEnumerable<TopProduct> topProducts,
        IEnumerable<PaymentBreakdown> payments, CancellationToken cancellationToken, IProgress<OperationProgress>? progress)
    {
        progress?.Report(new OperationProgress("Menyiapkan workbook laporan...", 0));
        cancellationToken.ThrowIfCancellationRequested();
        using var workbook = new XLWorkbook();

        var summarySheet = workbook.Worksheets.Add("Ringkasan");
        summarySheet.Cell(1, 1).Value = "LAPORAN PENJUALAN";
        summarySheet.Range(1, 1, 1, 4).Merge();
        StyleTitle(summarySheet.Cell(1, 1));
        summarySheet.Cell(2, 1).Value = SpreadsheetText.Safe(string.IsNullOrWhiteSpace(storeName) ? "HeePOS" : storeName);
        summarySheet.Range(2, 1, 2, 4).Merge();
        summarySheet.Cell(2, 1).Style.Font.Bold = true;
        summarySheet.Cell(3, 1).Value = $"Periode: {from:dd/MM/yyyy} — {to:dd/MM/yyyy}";
        summarySheet.Range(3, 1, 3, 4).Merge();
        summarySheet.Cell(4, 1).Value = "Dibuat: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm");
        summarySheet.Range(4, 1, 4, 4).Merge();

        var row = 6;
        AddLabelValue(summarySheet, row++, "Transaksi", summary.Transactions);
        AddLabelValue(summarySheet, row++, "Penjualan kotor", summary.GrossSales, true);
        AddLabelValue(summarySheet, row++, "Diskon", summary.Discounts, true);
        AddLabelValue(summarySheet, row++, "Pajak", summary.Tax, true);
        AddLabelValue(summarySheet, row++, "Penjualan bersih", summary.NetSales, true);
        AddLabelValue(summarySheet, row++, "Laba kotor", summary.Profit, true);
        AddLabelValue(summarySheet, row++, "Retur (transaksi)", summary.Returns);
        AddLabelValue(summarySheet, row++, "Nilai retur", summary.Refunds, true);
        summarySheet.Cell(row + 1, 1).Value = "Penjualan bersih termasuk pajak, setelah retur pada tanggal retur. Biaya barang dibalik hanya jika kembali ke stok.";
        summarySheet.Range(row + 1, 1, row + 1, 4).Merge();
        summarySheet.Cell(row + 1, 1).Style.Alignment.WrapText = true;
        summarySheet.Row(row + 1).Height = 45;
        summarySheet.Columns(1, 4).AdjustToContents();
        summarySheet.Column(1).Width = Math.Max(summarySheet.Column(1).Width, 24);
        summarySheet.Column(2).Width = Math.Max(summarySheet.Column(2).Width, 18);

        var dailySheet = workbook.Worksheets.Add("Harian");
        AddHeader(dailySheet, 1, "Tanggal", "Transaksi", "Penjualan", "Laba");
        row = 2;
        foreach (var point in daily)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dailySheet.Cell(row, 1).Value = point.Date;
            dailySheet.Cell(row, 1).Style.DateFormat.Format = "dd/mm/yyyy";
            dailySheet.Cell(row, 2).Value = point.Transactions;
            dailySheet.Cell(row, 3).Value = point.Total;
            dailySheet.Cell(row, 4).Value = point.Profit;
            dailySheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0";
            dailySheet.Cell(row, 4).Style.NumberFormat.Format = "#,##0";
            row++;
        }
        if (row > 2)
        {
            dailySheet.Cell(row, 1).Value = "TOTAL";
            dailySheet.Cell(row, 1).Style.Font.Bold = true;
            dailySheet.Cell(row, 2).Value = daily.Sum(d => d.Transactions);
            dailySheet.Cell(row, 3).Value = daily.Sum(d => d.Total);
            dailySheet.Cell(row, 4).Value = daily.Sum(d => d.Profit);
            dailySheet.Cell(row, 2).Style.Font.Bold = true;
            dailySheet.Cell(row, 3).Style.Font.Bold = true;
            dailySheet.Cell(row, 4).Style.Font.Bold = true;
            dailySheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0";
            dailySheet.Cell(row, 4).Style.NumberFormat.Format = "#,##0";
        }
        FinishSheet(dailySheet, 4);

        var topSheet = workbook.Worksheets.Add("Produk Terlaris");
        AddHeader(topSheet, 1, "No", "Barang", "Qty", "Penjualan");
        row = 2;
        var number = 1;
        foreach (var product in topProducts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            topSheet.Cell(row, 1).Value = number++;
            topSheet.Cell(row, 2).Value = SpreadsheetText.Safe(product.Name);
            topSheet.Cell(row, 3).Value = product.Qty;
            topSheet.Cell(row, 4).Value = product.Revenue;
            topSheet.Cell(row, 4).Style.NumberFormat.Format = "#,##0";
            row++;
        }
        FinishSheet(topSheet, 4);
        topSheet.Column(2).Width = 36;

        var paymentSheet = workbook.Worksheets.Add("Pembayaran");
        AddHeader(paymentSheet, 1, "Metode", "Transaksi", "Total");
        row = 2;
        foreach (var payment in payments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            paymentSheet.Cell(row, 1).Value = SpreadsheetText.Safe(payment.Method);
            paymentSheet.Cell(row, 2).Value = payment.Transactions;
            paymentSheet.Cell(row, 3).Value = payment.Total;
            paymentSheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0";
            row++;
        }
        FinishSheet(paymentSheet, 3);

        progress?.Report(new OperationProgress("Menulis file Excel...", 90));
        cancellationToken.ThrowIfCancellationRequested();
        workbook.SaveAs(path);
    }

    private static void AddLabelValue(IXLWorksheet sheet, int row, string label, long value, bool money = false)
    {
        sheet.Cell(row, 1).Value = label;
        sheet.Cell(row, 2).Value = value;
        if (money) sheet.Cell(row, 2).Style.NumberFormat.Format = "#,##0";
    }

    private static void AddHeader(IXLWorksheet sheet, int row, params string[] headers)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = sheet.Cell(row, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#6D28D9");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }
        sheet.Row(row).Height = 22;
    }

    private static void StyleTitle(IXLCell cell)
    {
        cell.Style.Font.Bold = true;
        cell.Style.Font.FontSize = 16;
        cell.Style.Font.FontColor = XLColor.FromHtml("#4C1D95");
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static void FinishSheet(IXLWorksheet sheet, int columns)
    {
        sheet.SheetView.FreezeRows(1);
        sheet.Columns(1, columns).AdjustToContents();
        sheet.Column(1).Width = Math.Max(sheet.Column(1).Width, 12);
        var used = sheet.RangeUsed();
        if (used is not null)
            used.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
    }
}
