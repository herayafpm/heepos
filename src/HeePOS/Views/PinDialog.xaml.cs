using System.Windows;
using System.Windows.Input;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class PinDialog : Window
{
    private readonly AuthService _auth;

    public PinDialog(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        Loaded += (_, _) =>
        {
            var locked = _auth.PinLockRemainingSeconds();
            if (locked > 0)
                ErrorText.Text = $"PIN terkunci. Coba lagi dalam {locked} detik.";
            PinBox.Focus();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void PinBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) TryAccept();
    }

    private void PinBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        PinPlaceholder.Visibility = PinBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TryAccept()
    {
        var locked = _auth.PinLockRemainingSeconds();
        if (locked > 0)
        {
            ErrorText.Text = $"PIN terkunci. Coba lagi dalam {locked} detik.";
            PinBox.Clear();
            PinBox.Focus();
            return;
        }

        if (_auth.VerifyPin(PinBox.Password))
        {
            DialogResult = true;
            return;
        }

        PinBox.Clear();
        PinBox.Focus();

        var remainingLock = _auth.PinLockRemainingSeconds();
        if (remainingLock > 0)
        {
            ErrorText.Text = $"Terlalu banyak percobaan. PIN terkunci selama {remainingLock} detik.";
            DialogResult = false;
            return;
        }

        var left = _auth.PinAttemptsLeft;
        ErrorText.Text = $"PIN salah. Sisa percobaan {left}.";
        if (left <= 0)
        {
            ErrorText.Text = "Terlalu banyak percobaan. PIN terkunci sementara.";
            DialogResult = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
