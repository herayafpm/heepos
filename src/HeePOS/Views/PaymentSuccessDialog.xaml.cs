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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
