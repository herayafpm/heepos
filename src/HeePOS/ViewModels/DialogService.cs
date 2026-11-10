using System.Windows;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;
using Microsoft.Win32;

namespace HeePOS.ViewModels;

public sealed class DiscountInput
{
    public bool IsPercent { get; init; }
    public long Value { get; init; }
}

public sealed class DialogService
{
    private readonly AuthService _auth;
    private readonly ReceiptService _receipt;
    private readonly SettingsRepository _settings;

    public DialogService(AuthService auth, ReceiptService receipt, SettingsRepository settings)
    {
        _auth = auth;
        _receipt = receipt;
        _settings = settings;
    }

    private static Window? Owner => Application.Current?.MainWindow;

    public bool PrintReport(string title, string body) => _receipt.PrintReport(title, body);

    public bool RequireOwner()
    {
        if (!OperatorSession.IsOwner) { Error("Masuk sebagai pemilik untuk tindakan ini."); return false; }
        if (!_auth.PinEnabled) return true;

        var dialog = new PinDialog(_auth)
        {
            Owner = Owner
        };
        return dialog.ShowDialog() == true;
    }

    public bool Confirm(string message, string title = "Konfirmasi")
        => MessageBox.Show(Owner!, message, title, MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void Info(string message, string title = "Informasi")
        => MessageBox.Show(Owner!, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void Error(string message, string title = "Terjadi Kesalahan")
        => MessageBox.Show(Owner!, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public DiscountInput? AskDiscount(string title, string subject)
    {
        if (!RequireOwner()) return null;
        var dialog = new DiscountDialog(title, subject) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public void ShowPaymentSuccess(Sale sale)
    {
        var dialog = new PaymentSuccessDialog(sale, _receipt, _settings.AutoPrint) { Owner = Owner };
        dialog.ShowDialog();
    }

    public string? PickFile(string filter, string title)
    {
        var dialog = new OpenFileDialog { Filter = filter, Title = title, CheckFileExists = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? SaveFile(string filter, string defaultName, string title)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = defaultName, Title = title };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }
}
