using System.Windows;
using System.Windows.Media.Imaging;
using HeePOS.Infrastructure;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class PinSetupWindow : Window
{
    private readonly AuthService _auth;
    private readonly bool _supportRecovery;
    private string _pin = "";
    private string _secret = "";

    public PinSetupWindow(AuthService auth, bool supportRecovery = false)
    {
        InitializeComponent();
        _auth = auth;
        _supportRecovery = supportRecovery;
        Loaded += (_, _) => PinBox.Focus();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        var pin = PinBox.Password;
        if (!_auth.ValidatePinFormat(pin))
        {
            ErrorText.Text = "PIN harus terdiri dari 4 sampai 8 angka.";
            return;
        }

        if (pin != ConfirmBox.Password)
        {
            ErrorText.Text = "Ulangi PIN tidak sama.";
            return;
        }

        _pin = pin;
        _secret = _auth.GenerateTotpSecret();
        var uri = _auth.BuildEnrollmentUri(_secret);

        try
        {
            QrImage.Source = UiImages.FromPng(QrisService.GeneratePng(uri, 6));
        }
        catch
        {
            Step2Error.Text = "QR gagal dibuat. Gunakan kode manual di bawah.";
        }

        SecretText.Text = FormatSecret(_secret);
        Step1Panel.Visibility = Visibility.Collapsed;
        Step2Panel.Visibility = Visibility.Visible;
        CodeBox.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        Step2Panel.Visibility = Visibility.Collapsed;
        Step1Panel.Visibility = Visibility.Visible;
        PinBox.Focus();
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_auth.ValidateEnrollmentCode(_secret, CodeBox.Text))
            {
                Step2Error.Text = _auth.TotpErrorMessage;
                return;
            }

            if (!_auth.ValidatePinFormat(_pin))
            {
                Step2Error.Text = "PIN tidak valid. Kembali dan buat ulang.";
                return;
            }

            if (_supportRecovery) _auth.CompleteSupportRecovery(_pin, _secret, CodeBox.Text);
            else _auth.EnablePin(_pin, _secret, CodeBox.Text);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("auth.pin", "Gagal mengaktifkan PIN/authenticator", ex);
            Step2Error.Text = ex.Message;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(_secret); }
        catch { /* clipboard tidak tersedia */ }
    }

    private void PinBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        PinPlaceholder.Visibility = PinBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ConfirmBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        ConfirmPlaceholder.Visibility = ConfirmBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string FormatSecret(string secret)
        => string.Join(" ", secret.Chunk(4).Select(c => new string(c)));
}
