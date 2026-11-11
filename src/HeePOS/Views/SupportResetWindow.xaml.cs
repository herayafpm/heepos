using System.Windows;
using HeePOS.Infrastructure;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class SupportResetWindow : Window
{
    private readonly AuthService _auth;

    public SupportResetWindow(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        InstallIdText.Text = auth.InstallId;

        try
        {
            RequestBox.Text = auth.CreateSupportRequest();
        }
        catch (Exception ex)
        {
            AppLog.Error("auth.support", "Gagal membuat permintaan bantuan", ex);
            ErrorText.Text = ex.Message;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(RequestBox.Text); }
        catch { ErrorText.Text = "Clipboard tidak tersedia."; }
    }

    private void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TokenBox.Text))
        {
            ErrorText.Text = "Tempel token reset terlebih dahulu.";
            return;
        }

        try
        {
            var result = _auth.ApplySupportToken(TokenBox.Text);
            if (!result.Success) { ErrorText.Text = result.Message; return; }
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("auth.support", "Gagal memverifikasi token bantuan", ex);
            ErrorText.Text = ex.Message;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
