using System.Windows;
using HeePOS.Infrastructure;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class TotpResetWindow : Window
{
    private readonly AuthService _auth;

    public TotpResetWindow(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        Loaded += (_, _) => CodeBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!_auth.ValidatePinFormat(PinBox.Password))
        {
            ErrorText.Text = "PIN baru harus terdiri dari 4 sampai 8 angka.";
            return;
        }

        if (PinBox.Password != ConfirmBox.Password)
        {
            ErrorText.Text = "Ulangi PIN baru tidak sama.";
            return;
        }

        try
        {
            _auth.ResetPinWithTotp(CodeBox.Text, PinBox.Password);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("auth.pin", "Gagal mereset PIN dengan authenticator", ex);
            ErrorText.Text = ex.Message;
        }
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
}
