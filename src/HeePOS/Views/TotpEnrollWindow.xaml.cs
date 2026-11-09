using System.Windows;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class TotpEnrollWindow : Window
{
    private readonly AuthService _auth;
    private readonly string _secret;

    public TotpEnrollWindow(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        _secret = auth.GenerateTotpSecret();
        var uri = auth.BuildEnrollmentUri(_secret);

        try { QrImage.Source = UiImages.FromPng(QrisService.GeneratePng(uri, 6)); }
        catch { ErrorText.Text = "QR gagal dibuat. Gunakan kode manual."; }

        SecretText.Text = FormatSecret(_secret);
        Loaded += (_, _) => CodeBox.Focus();
    }

    public string? ResultSecret { get; private set; }
    public string? ResultCode { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!_auth.ValidateEnrollmentCode(_secret, CodeBox.Text))
        {
            ErrorText.Text = "Kode tidak valid. Periksa jam ponsel dan coba lagi.";
            return;
        }

        ResultSecret = _secret;
        ResultCode = CodeBox.Text;
        DialogResult = true;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(_secret); } catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string FormatSecret(string secret)
        => string.Join(" ", secret.Chunk(4).Select(c => new string(c)));
}
