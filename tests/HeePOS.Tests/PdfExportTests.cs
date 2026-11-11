using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class PdfExportTests
{
    [Fact]
    public void Exports_flow_document_to_pdf_on_sta_thread()
    {
        Exception? failure = null;
        long size = 0;
        var path = Path.Combine(TestBootstrap.DataDirectory, "pdf-" + Guid.NewGuid().ToString("N") + ".pdf");

        var thread = new Thread(() =>
        {
            try
            {
                var document = new FlowDocument(new Paragraph(new Run("HeePOS PDF export test")))
                {
                    PagePadding = new Thickness(40)
                };
                PdfExportService.Save(document, 500, 700, path, "Test PDF");
                var bytes = File.ReadAllBytes(path);
                size = bytes.Length;
                Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        try
        {
            if (failure is not null) throw failure;
            Assert.True(size > 500, $"PDF terlalu kecil: {size} byte");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
