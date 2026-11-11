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
