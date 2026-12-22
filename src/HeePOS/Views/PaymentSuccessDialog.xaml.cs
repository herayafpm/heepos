using HeePOS.Infrastructure;
using System.Windows;
using Microsoft.Win32;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class PaymentSuccessDialog : Window
{
    private readonly Sale _sale;
    private readonly ReceiptService _receipt;
    private readonly bool _autoPrint;

    public PaymentSuccessDialog(Sale sale, ReceiptService receipt, bool autoPrint)
    {
        InitializeComponent();
        _sale = sale;
        _receipt = receipt;
        _autoPrint = autoPrint;

        InvoiceText.Text = sale.Number;
        TotalText.Text = Money.Format(sale.Total);
        PaidText.Text = Money.Format(sale.PaidAmount);
        ChangeText.Text = Money.Format(sale.ChangeAmount);
        MethodText.Text = sale.PaymentDetail;

        Loaded += (_, _) =>
        {
            if (_autoPrint)
            {
                var printed = _receipt.Print(sale, showDialog: false);
                if (!printed)
                    MethodText.Text = sale.PaymentDetail + "\n(Struk belum tercetak. Tekan Cetak Struk.)";
            }
        };
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        _receipt.Print(_sale, showDialog: true);
    }

    private void Pdf_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = $"Struk-{_sale.Number}.pdf"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _receipt.SaveReceiptPdf(_sale, dialog.FileName);
            MethodText.Text = _sale.PaymentDetail + "\nPDF disimpan: " + dialog.FileName;
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, ex.Message, "Simpan PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void WhatsApp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var member = _sale.MemberId is long id ? new Data.MemberRepository().GetById(id) : null;
            var phone = member?.Phone ?? "";
            if (string.IsNullOrWhiteSpace(phone))
                phone = Views.TradingDialog.AskText("Struk WhatsApp", "Nomor WhatsApp pelanggan", "", "Contoh: 08123456789") ?? "";
            if (string.IsNullOrWhiteSpace(phone)) return;
            var pdf = TrySaveReceiptPdf();
            var url = DigitalReceiptService.WhatsAppUrl(phone, _sale, settings: null, pdfPath: pdf);
            DigitalReceiptService.OpenUrl(url);
            MethodText.Text = _sale.PaymentDetail + "\nStruk WhatsApp disiapkan." + (pdf is null ? "" : " PDF: " + pdf);
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, ex.Message, "Struk WhatsApp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Email_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var member = _sale.MemberId is long id ? new Data.MemberRepository().GetById(id) : null;
            var email = member?.Email ?? "";
            if (string.IsNullOrWhiteSpace(email))
                email = Views.TradingDialog.AskText("Struk Email", "Alamat email pelanggan", "", "Contoh: pelanggan@email.com") ?? "";
            if (string.IsNullOrWhiteSpace(email)) return;
            var pdf = TrySaveReceiptPdf();
            var url = DigitalReceiptService.MailtoUrl(email, _sale, settings: null, pdfPath: pdf);
            DigitalReceiptService.OpenUrl(url);
            MethodText.Text = _sale.PaymentDetail + "\nEmail struk disiapkan." + (pdf is null ? "" : " PDF: " + pdf);
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, ex.Message, "Struk Email", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string? TrySaveReceiptPdf()
    {
        try { return DigitalReceiptService.SavePdf(_sale); }
        catch (Exception ex)
        {
            AppLog.Warning("receipt", "Gagal menyimpan PDF struk digital: " + ex.Message);
            return null;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
