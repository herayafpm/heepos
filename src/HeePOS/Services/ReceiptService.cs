using HeePOS.Infrastructure;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Models;

namespace HeePOS.Services;

public sealed class ReceiptService
{
    private readonly SettingsRepository _settings;

    public ReceiptService(SettingsRepository settings) => _settings = settings;

    public string StoreName => _settings.StoreName;

    public bool Print(Sale sale, bool showDialog = true, bool reprint = false)
    {
        var profile = GetProfile();
        if (!profile.IsA4)
        {
            var lines = sale.Items.Sum(i => i.DiscountAmount > 0 ? 2 : 1);
            var estimated = 260 + lines * (profile.FontSize * 2.2);
            profile = profile with { FixedHeight = Math.Max(400, Math.Round(estimated)) };
        }

        var document = BuildDocument(sale, profile, reprint);

        var dialog = new PrintDialog();
        var savedPrinter = _settings.Get("receipt.printer");
        if (!string.IsNullOrWhiteSpace(savedPrinter))
        {
            try
            {
                using var server = new LocalPrintServer();
                dialog.PrintQueue = new PrintQueue(server, savedPrinter);
            }
            catch { /* printer tersimpan tidak tersedia */ }
        }

        if (showDialog && dialog.ShowDialog() != true) return false;
        if (dialog.PrintQueue is null) return false;

        _settings.Set("receipt.printer", dialog.PrintQueue.FullName);

        try
        {
            var ticket = dialog.PrintTicket;
            if (ticket is not null)
            {
                if (profile.IsA4)
                    ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
                else
                    ticket.PageMediaSize = new PageMediaSize(profile.WidthDip, profile.HeightDip);
                dialog.PrintTicket = ticket;
            }
        }
        catch { /* driver tidak mendukung ukuran kustom; gunakan setelan printer */ }

        try
        {
            var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.PageSize = new Size(profile.WidthDip, profile.HeightDip);
            dialog.PrintDocument(paginator, "Struk " + sale.Number);
            return true;
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Gagal mencetak: " + ex.Message, "Cetak Struk",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    public bool PrintReport(string title, string body)
    {
        var profile = new ReceiptProfile(793.7, 1122.5, 48, 11, "Segoe UI", true, 210);
        var document = BuildReportDocument(title, body, profile);
        var dialog = new PrintDialog();
        var savedPrinter = _settings.Get("report.printer");
        if (!string.IsNullOrWhiteSpace(savedPrinter))
        {
            try
            {
                using var server = new LocalPrintServer();
                dialog.PrintQueue = new PrintQueue(server, savedPrinter);
            }
            catch { }
        }

        if (dialog.ShowDialog() != true) return false;
        if (dialog.PrintQueue is null) return false;
        _settings.Set("report.printer", dialog.PrintQueue.FullName);

        try
        {
            var ticket = dialog.PrintTicket;
            if (ticket is not null)
            {
                ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
                dialog.PrintTicket = ticket;
            }
        }
        catch { }

        try
        {
            var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.PageSize = new Size(793.7, 1122.5);
            dialog.PrintDocument(paginator, title);
            return true;
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Gagal mencetak laporan: " + ex.Message, "Cetak Laporan",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    public void SaveReceiptPdf(Sale sale, string path, bool reprint = false)
    {
        var profile = GetProfile();
        if (!profile.IsA4)
        {
            var lines = sale.Items.Sum(i => i.DiscountAmount > 0 ? 2 : 1);
            var estimated = 260 + lines * (profile.FontSize * 2.2);
            profile = profile with { FixedHeight = Math.Max(400, Math.Round(estimated)) };
        }
        var document = BuildDocument(sale, profile, reprint);
        PdfExportService.Save(document, profile.WidthDip, profile.HeightDip, path,
            "Struk " + sale.Number);
    }

    public void SaveReportPdf(string title, string body, string path)
        => PdfExportService.SaveText(title, body, path);

    public FlowDocument BuildDocument(Sale sale, ReceiptProfile? customProfile = null, bool reprint = false)
    {
        var profile = customProfile ?? GetProfile();
        var doc = new FlowDocument
        {
            PageWidth = profile.WidthDip,
            PageHeight = profile.HeightDip,
            PagePadding = new Thickness(profile.Margin),
            ColumnWidth = profile.WidthDip,
            FontFamily = new FontFamily(profile.Font),
            FontSize = profile.FontSize,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        AddLogo(doc, profile);
        if (reprint)
            doc.Blocks.Add(Paragraph("SALINAN", profile.FontSize + 3, FontWeights.Bold, TextAlignment.Center));

        doc.Blocks.Add(Paragraph(_settings.StoreName.ToUpperInvariant(), profile.FontSize + 3, FontWeights.Bold, TextAlignment.Center));
        if (!string.IsNullOrWhiteSpace(_settings.StoreAddress))
            doc.Blocks.Add(Paragraph(_settings.StoreAddress, profile.FontSize - 0.5, FontWeights.Normal, TextAlignment.Center));
        if (!string.IsNullOrWhiteSpace(_settings.StorePhone))
            doc.Blocks.Add(Paragraph(_settings.StorePhone, profile.FontSize - 0.5, FontWeights.Normal, TextAlignment.Center));

        doc.Blocks.Add(Divider());

        doc.Blocks.Add(Paragraph($"No.  : {sale.Number}", profile.FontSize, FontWeights.Normal, TextAlignment.Left));
        doc.Blocks.Add(Paragraph($"Tgl  : {sale.CreatedAt:dd/MM/yyyy HH:mm}", profile.FontSize, FontWeights.Normal, TextAlignment.Left));
        doc.Blocks.Add(Paragraph($"Kasir: {(string.IsNullOrWhiteSpace(sale.OperatorName) ? "Belum tercatat" : sale.OperatorName)}", profile.FontSize, FontWeights.Normal, TextAlignment.Left));
        if (!string.IsNullOrWhiteSpace(sale.MemberName))
            doc.Blocks.Add(Paragraph($"Member: {sale.MemberName}", profile.FontSize, FontWeights.Normal, TextAlignment.Left));

        doc.Blocks.Add(Divider());

        var itemTable = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        itemTable.Columns.Add(new TableColumn { Width = new GridLength(profile.IsA4 ? 4 : 3, GridUnitType.Star) });
        itemTable.Columns.Add(new TableColumn { Width = new GridLength(profile.IsA4 ? 2 : 1.6, GridUnitType.Star) });
        itemTable.Columns.Add(new TableColumn { Width = new GridLength(profile.IsA4 ? 2 : 1.6, GridUnitType.Star) });
        var itemGroup = new TableRowGroup();
        itemTable.RowGroups.Add(itemGroup);

        foreach (var item in sale.Items)
        {
            var row = new TableRow();
            row.Cells.Add(Cell($"{item.Name} ({item.UnitName})", profile.FontSize, TextAlignment.Left));
            row.Cells.Add(Cell($"{item.Qty:N0} x {item.UnitPrice:N0}", profile.FontSize, TextAlignment.Center));
            row.Cells.Add(Cell((item.UnitPrice * item.Qty).ToString("N0"), profile.FontSize, TextAlignment.Right));
            itemGroup.Rows.Add(row);

            if (item.DiscountAmount > 0)
            {
                var discRow = new TableRow();
                discRow.Cells.Add(Cell("  Diskon", profile.FontSize - 1, TextAlignment.Left));
                discRow.Cells.Add(Cell("", profile.FontSize - 1, TextAlignment.Center));
                discRow.Cells.Add(Cell("-" + item.DiscountAmount.ToString("N0"), profile.FontSize - 1, TextAlignment.Right));
                itemGroup.Rows.Add(discRow);
            }
        }
        doc.Blocks.Add(itemTable);

        doc.Blocks.Add(Divider());

        var totals = new Table { CellSpacing = 0 };
        totals.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        totals.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var totalsGroup = new TableRowGroup();
        totals.RowGroups.Add(totalsGroup);

        AddTotalRow(totalsGroup, "Subtotal", sale.Subtotal + sale.ItemDiscountTotal, profile);
        if (sale.ItemDiscountTotal > 0)
            AddTotalRow(totalsGroup, "Diskon item", -sale.ItemDiscountTotal, profile);
        if (sale.TransactionDiscount > 0)
            AddTotalRow(totalsGroup, "Diskon", -sale.TransactionDiscount, profile);
        if (sale.MemberDiscount > 0)
            AddTotalRow(totalsGroup, "Poin member", -sale.MemberDiscount, profile);
        if (sale.TierDiscount > 0)
            AddTotalRow(totalsGroup, "Diskon tier member", -sale.TierDiscount, profile);
        if (sale.PromoDiscount > 0)
            AddTotalRow(totalsGroup, "Promo " + sale.PromoLabel, -sale.PromoDiscount, profile);
        if (sale.VoucherDiscount > 0)
            AddTotalRow(totalsGroup, "Voucher " + sale.VoucherCode, -sale.VoucherDiscount, profile);
        if (sale.TaxAmount > 0)
            AddTotalRow(totalsGroup, $"Pajak ({sale.TaxRate:0.##}%)" + (sale.TaxIncluded ? " *" : ""), sale.TaxAmount, profile);

        if (sale.Rounding > 0)
            AddTotalRow(totalsGroup, "Pembulatan", -sale.Rounding, profile);

        var totalRow = new TableRow();
        totalRow.Cells.Add(Cell("TOTAL", profile.FontSize + 2, TextAlignment.Left, FontWeights.Bold));
        totalRow.Cells.Add(Cell(sale.Total.ToString("N0"), profile.FontSize + 2, TextAlignment.Right, FontWeights.Bold));
        totalsGroup.Rows.Add(totalRow);

        if (sale.Payments.Count > 0)
        {
            foreach (var payment in sale.Payments)
                AddTotalRow(totalsGroup, payment.Method, payment.Amount, profile);
        }
        else
        {
            AddTotalRow(totalsGroup, sale.PaymentMethod, sale.PaidAmount, profile);
        }
        if (sale.ChangeAmount > 0)
            AddTotalRow(totalsGroup, "Kembali", sale.ChangeAmount, profile);
        if (sale.CreditBalanceAfter is long creditAfter)
            AddTotalRow(totalsGroup, "Sisa utang kasbon", creditAfter, profile);
        if (sale.PointsEarned > 0)
            AddTotalRow(totalsGroup, "Poin didapat", sale.PointsEarned, profile);
        if (sale.PointsRedeemed > 0)
            AddTotalRow(totalsGroup, "Poin ditukar", sale.PointsRedeemed, profile);

        doc.Blocks.Add(totals);
        doc.Blocks.Add(Divider());

        if (sale.TaxAmount > 0 && sale.TaxIncluded)
            doc.Blocks.Add(Paragraph("* Harga sudah termasuk pajak", profile.FontSize - 1.5, FontWeights.Normal, TextAlignment.Left));
        if (!string.IsNullOrWhiteSpace(sale.PaymentDetail))
            doc.Blocks.Add(Paragraph(sale.PaymentDetail, profile.FontSize - 1, FontWeights.Normal, TextAlignment.Left));

        doc.Blocks.Add(Paragraph(_settings.ReceiptFooter, profile.FontSize, FontWeights.Normal, TextAlignment.Center));
        doc.Blocks.Add(Paragraph("Barang yang sudah dibeli tidak dapat ditukar tanpa struk.", profile.FontSize - 2, FontWeights.Normal, TextAlignment.Center));

        return doc;
    }

    public FlowDocument BuildReportDocument(string title, string body, ReceiptProfile? customProfile = null)
    {
        var profile = customProfile ?? GetProfile();
        var doc = new FlowDocument
        {
            PageWidth = profile.IsA4 ? 793.7 : profile.WidthDip,
            PageHeight = profile.IsA4 ? 1122.5 : profile.HeightDip,
            PagePadding = new Thickness(profile.IsA4 ? 48 : profile.Margin),
            ColumnWidth = profile.IsA4 ? 697 : profile.WidthDip,
            FontFamily = new FontFamily(profile.IsA4 ? "Segoe UI" : profile.Font),
            FontSize = profile.IsA4 ? 11 : profile.FontSize,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };
        doc.Blocks.Add(Paragraph(title, 16, FontWeights.Bold, TextAlignment.Center));
        doc.Blocks.Add(Paragraph(_settings.StoreName, 11, FontWeights.Normal, TextAlignment.Center));
        doc.Blocks.Add(new Paragraph(new Run(body)) { Margin = new Thickness(0, 16, 0, 0) });
        return doc;
    }

    public ReceiptProfile GetProfile()
    {
        var profile = _settings.ReceiptProfile;
        return profile switch
        {
            "58" => new ReceiptProfile(219.2, null, 6, 8.5, "Consolas", false, 58),
            "80" => new ReceiptProfile(302.4, null, 8, 10, "Consolas", false, 80),
            "A4" => new ReceiptProfile(793.7, 1122.5, 48, 11, "Segoe UI", true, 210),
            _ => new ReceiptProfile(MmToDip(_settings.ReceiptCustomWidthMm), null, 8, 10, "Consolas", false,
                _settings.ReceiptCustomWidthMm)
        };
    }

    private void AddLogo(FlowDocument doc, ReceiptProfile profile)
    {
        var path = _settings.ReceiptLogoPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            var maxWidth = Math.Max(40, profile.WidthDip - profile.Margin * 2);
            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                MaxWidth = maxWidth,
                MaxHeight = 70,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            doc.Blocks.Add(new BlockUIContainer(image) { Margin = new Thickness(0, 0, 0, 4) });
        }
        catch
        {
            // Logo rusak/tidak terbaca: struk tetap dicetak tanpa logo.
        }
    }

    private static void AddTotalRow(TableRowGroup group, string label, long value, ReceiptProfile profile)
    {
        var row = new TableRow();
        row.Cells.Add(Cell(label, profile.FontSize, TextAlignment.Left));
        row.Cells.Add(Cell(value.ToString("N0"), profile.FontSize, TextAlignment.Right));
        group.Rows.Add(row);
    }

    private static TableCell Cell(string text, double size, TextAlignment align, FontWeight? weight = null)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            FontSize = size,
            TextAlignment = align,
            Margin = new Thickness(0, 0, 0, 1),
            FontWeight = weight ?? FontWeights.Normal
        };
        return new TableCell(paragraph) { Padding = new Thickness(0, 0, 2, 0) };
    }

    private static Paragraph Paragraph(string text, double size, FontWeight weight, TextAlignment align)
        => new(new Run(text))
        {
            FontSize = size,
            FontWeight = weight,
            TextAlignment = align,
            Margin = new Thickness(0, 0, 0, 1)
        };

    private static Paragraph Divider()
        => new()
        {
            BorderBrush = Brushes.Black,
            BorderThickness = new Thickness(0, 0, 0, 0.8),
            Margin = new Thickness(0, 3, 0, 3),
            FontSize = 1
        };

    private static double MmToDip(int mm) => mm * 96.0 / 25.4;
}

public sealed record ReceiptProfile(
    double WidthDip,
    double? FixedHeight,
    double Margin,
    double FontSize,
    string Font,
    bool IsA4,
    int WidthMm)
{
    public double HeightDip
    {
        get
        {
            if (FixedHeight.HasValue) return FixedHeight.Value;
            // Perkiraan tinggi kertas struk; printer thermal akan memotong sesuai panjang isi.
            var estimated = Math.Max(300, WidthDip * 1.9);
            return Math.Round(estimated);
        }
    }
}
