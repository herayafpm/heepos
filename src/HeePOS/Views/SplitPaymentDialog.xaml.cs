using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class SplitPaymentDialog : Window
{
    private readonly long _total;
    private readonly long _kasbonAvailable;

    public SplitPaymentDialog(long total, SettingsRepository settings, Member? member = null)
    {
        InitializeComponent();
        _total = total;
        AccountBox.ItemsSource = settings.PaymentAccounts;
        AccountBox.SelectedIndex = 0;
        TotalText.Text = "Total transaksi: " + Money.Format(total);
        CashPanel.Visibility = settings.CashEnabled ? Visibility.Visible : Visibility.Collapsed;
        QrisPanel.Visibility = settings.QrisEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (member is { IsActive: true, CreditLimit: > 0 })
        {
            KasbonPanel.Visibility = Visibility.Visible;
            KasbonLabel.Text = $"Kasbon {member.Name} (sisa batas {Money.Format(member.CreditAvailable)})";
            _kasbonAvailable = member.CreditAvailable;
        }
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
        var paid = Math.Min(long.MaxValue, (decimal)Parse(CashBox) + Parse(QrisBox) + Parse(TransferBox) + (KasbonPanel.IsVisible ? Parse(KasbonBox) : 0));
        PaidText.Text = Money.Format((long)paid);
        ChangeText.Text = Money.Format((long)Math.Max(0, paid - _total));
    }

    private void Pay_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        Payments.Clear();
        foreach (var box in new[] { CashBox, QrisBox, TransferBox, KasbonBox })
            if (box.IsVisible && !string.IsNullOrWhiteSpace(box.Text) && (!Money.TryParse(box.Text, out var amount) || amount < 0))
            { ErrorText.Text = "Nominal pembayaran tidak valid."; return; }
        AddIfVisible(CashPanel, CashBox, "Tunai", "Tunai");
        if (KasbonPanel.Visibility == Visibility.Visible && Parse(KasbonBox) > _kasbonAvailable)
        {
            ErrorText.Text = $"Kasbon melebihi sisa batas {Money.Format(_kasbonAvailable)}.";
            return;
        }
        AddIfVisible(KasbonPanel, KasbonBox, "Kasbon", "Kasbon");
        AddIfVisible(QrisPanel, QrisBox, "QRIS", "QRIS (dikonfirmasi manual)");
        if (TransferPanel.Visibility == Visibility.Visible && Parse(TransferBox) > 0 && AccountBox.SelectedItem is not PaymentAccount)
        {
            ErrorText.Text = "Pilih rekening tujuan transfer. Tambahkan rekening di Pengaturan jika belum tersedia.";
            return;
        }
        AddIfVisible(TransferPanel, TransferBox, "Transfer", (AccountBox.SelectedItem as PaymentAccount)?.DisplayName ?? "");

        var paidDecimal = Payments.Sum(p => (decimal)p.Amount);
        if (paidDecimal > long.MaxValue) { ErrorText.Text = "Total pembayaran terlalu besar."; return; }
        var paid = (long)paidDecimal;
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
