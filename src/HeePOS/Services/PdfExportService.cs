using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace HeePOS.Services;

/// <summary>
/// Direct PDF export without the Windows print dialog. The existing WPF
/// FlowDocument is paginated and rendered as page images, so receipts, reports,
/// purchase orders, and opname documents share one export path.
/// </summary>
public static class PdfExportService
{
    private const double RenderDpi = 144;
    private const double DipToPoint = 72.0 / 96.0;

    /// <summary>
    /// Text reports are drawn as real PDF text (selectable/searchable), paginated
    /// with a monospace font. Receipts and tabular FlowDocuments keep the visual
    /// image renderer below.
    /// </summary>
    public static void SaveText(string title, string body, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Lokasi PDF tidak valid.", nameof(path));
        title ??= "";
        body ??= "";
        var temporary = path + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using var pdf = new PdfDocument();
            pdf.Info.Title = title;
            var page = NewTextPage(pdf);
            XGraphics? graphics = null;
            try
            {
                graphics = XGraphics.FromPdfPage(page);
                var titleFont = new XFont("Courier New", 12, XFontStyleEx.Bold);
                var bodyFont = new XFont("Courier New", 8.5, XFontStyleEx.Regular);
                var margin = 40.0;
                var width = page.Width.Point - margin * 2;
                var y = margin;
                graphics.DrawString(title, titleFont, XBrushes.Black,
                    new XRect(margin, y, width, 20), XStringFormats.TopLeft);
                y += 24;

                foreach (var raw in (body ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    foreach (var line in Wrap(raw, bodyFont, graphics, width).ToList())
                    {
                        if (y + 13 > page.Height.Point - margin)
                        {
                            graphics.Dispose();
                            page = NewTextPage(pdf);
                            graphics = XGraphics.FromPdfPage(page);
                            y = margin;
                        }
                        graphics.DrawString(line, bodyFont, XBrushes.Black,
                            new XRect(margin, y, width, 14), XStringFormats.TopLeft);
                        y += 12;
                    }
                }
            }
            finally
            {
                graphics?.Dispose();
            }
            pdf.Save(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch { }
            }
        }
    }

    private static PdfPage NewTextPage(PdfDocument document)
    {
        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        return page;
    }

    private static IEnumerable<string> Wrap(string line, XFont font, XGraphics graphics, double width)
    {
        if (line.Length == 0)
        {
            yield return "";
            yield break;
        }
        var start = 0;
        while (start < line.Length)
        {
            var length = Math.Min(line.Length - start, 200);
            while (length > 1 && graphics.MeasureString(line.Substring(start, length), font).Width > width)
                length--;
            yield return line.Substring(start, length);
            start += length;
        }
    }

    public static void Save(FlowDocument document, double widthDip, double heightDip,
        string path, string title)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Lokasi PDF tidak valid.", nameof(path));
        if (widthDip <= 0 || heightDip <= 0) throw new ArgumentException("Ukuran halaman PDF tidak valid.");

        document.PageWidth = widthDip;
        document.PageHeight = heightDip;
        document.ColumnWidth = Math.Max(1, widthDip - document.PagePadding.Left - document.PagePadding.Right);

        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(widthDip, heightDip);
        paginator.ComputePageCount();
        if (paginator.PageCount == 0)
            throw new InvalidOperationException("Dokumen tidak memiliki halaman untuk diekspor.");

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        var temporary = path + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var pdf = new PdfDocument())
            {
                pdf.Info.Title = title;
                for (var index = 0; index < paginator.PageCount; index++)
                {
                    var page = paginator.GetPage(index);
                    var width = Math.Max(1, (int)Math.Ceiling(page.Size.Width * RenderDpi / 96));
                    var height = Math.Max(1, (int)Math.Ceiling(page.Size.Height * RenderDpi / 96));
                    var bitmap = new RenderTargetBitmap(width, height, RenderDpi, RenderDpi, PixelFormats.Pbgra32);
                    bitmap.Render(page.Visual);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var imageStream = new MemoryStream();
                    encoder.Save(imageStream);
                    imageStream.Position = 0;

                    var pdfPage = pdf.AddPage();
                    pdfPage.Width = XUnit.FromPoint(page.Size.Width * DipToPoint);
                    pdfPage.Height = XUnit.FromPoint(page.Size.Height * DipToPoint);
                    using var graphics = XGraphics.FromPdfPage(pdfPage);
                    using var image = XImage.FromStream(imageStream);
                    graphics.DrawImage(image, 0, 0, pdfPage.Width.Point, pdfPage.Height.Point);
                }
                pdf.Save(temporary);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch { /* temporary file can be cleaned later */ }
            }
        }
    }
}
