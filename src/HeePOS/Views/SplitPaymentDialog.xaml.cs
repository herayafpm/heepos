using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class SplitPaymentDialog : Window
{
    private readonly long _total;

    public SplitPaymentDialog(long total, SettingsRepository settings)
    {
        InitializeComponent();
        _total = total;
        TotalText.Text = "Total transaksi: " + Money.Format(total);
        CashPanel.Visibility = settings.CashEnabled ? Visibility.Visible : Visibility.Collapsed;
        QrisPanel.Visibility = settings.QrisEnabled ? Visibility.Visible : Visibility.Collapsed;
        TransferPanel.Visibility = settings.TransferEnabled ? Visibility.Visible : Visibility.Collapsed;

        if (settings.CashEnabled) CashBox.Text = total.ToString("N0");
        else if (settings.QrisEnabled) QrisBox.Text = total.ToString("N0");
        else if (settings.TransferEnabled) TransferBox.Text = total.ToString("N0");
        UpdateSummary();
        Loaded += (_, _) =>
        {
            if (CashPanel.Visibility == Visibility.Visible) CashBox.Focus();
            else QrisBox.Focus();
        };
    }

    public List<SalePayment> Payments { get; } = new();

    private void Amount_TextChanged(object sender, TextChangedEventArgs e) => UpdateSummary();

    private long Parse(TextBox box)
        => Money.TryParse(box.Text, out var value) ? value : 0;

    private void UpdateSummary()
    {
        var paid = Parse(CashBox) + Parse(QrisBox) + Parse(TransferBox);
        PaidText.Text = Money.Format(paid);
        ChangeText.Text = Money.Format(Math.Max(0, paid - _total));
    }

    private void Pay_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        Payments.Clear();
        AddIfVisible(CashPanel, CashBox, "Tunai", "Tunai");
        AddIfVisible(QrisPanel, QrisBox, "QRIS", "QRIS (dikonfirmasi manual)");
        AddIfVisible(TransferPanel, TransferBox, "Transfer", "Transfer (dikonfirmasi manual)");

        var paid = Payments.Sum(p => p.Amount);
        if (Payments.Count == 0)
        {
            ErrorText.Text = "Isi minimal satu metode pembayaran.";
            return;
        }
        if (paid < _total)
        {
            ErrorText.Text = $"Pembayaran kurang {Money.Format(_total - paid)}.";
            return;
        }
        try
        {
            PaymentSettlement.CalculateChange(_total, Payments);
        }
        catch (InvalidOperationException ex)
        {
            ErrorText.Text = ex.Message;
            return;
        }

        DialogResult = true;
    }

    private void AddIfVisible(StackPanel panel, TextBox box, string method, string detail)
    {
        if (panel.Visibility != Visibility.Visible) return;
        var amount = Parse(box);
        if (amount <= 0) return;
        Payments.Add(new SalePayment { Method = method, Amount = amount, Detail = detail });
    }
}
