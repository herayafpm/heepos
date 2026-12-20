using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

/// <summary>
/// Halaman penuh untuk masuk, ganti operator, dan membuat akun pemilik pertama. Ditampilkan
/// menggantikan jendela utama, sehingga menu dan shortcut kasir tidak bisa dipakai sebelum masuk.
/// </summary>
internal sealed class AuthPage : Window
{
    private readonly StackPanel _fields = new();
    private readonly TextBlock _error = new()
        { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _submit = new() { IsDefault = true, Margin = new Thickness(0, 12, 0, 0) };

    internal AuthPage(string title, string description, string submitLabel, Action submit)
    {
        Title = "HeePOS — " + title;
        Width = 960; Height = 720; MinWidth = 520; MinHeight = 420;
        WindowState = WindowState.Maximized;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Background = TryFindResource("BackgroundBrush") as Brush ?? Brushes.WhiteSmoke;
        if (TryFindResource("TextBrush") is Brush text) Foreground = text;

        var form = new StackPanel();
        form.Children.Add(new TextBlock
        {
            Text = "HeePOS", FontSize = 30, FontWeight = FontWeights.Bold,
            Foreground = TryFindResource("PrimaryBrush") as Brush ?? Brushes.Indigo,
        });
        form.Children.Add(new TextBlock
            { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
        form.Children.Add(new TextBlock
        {
            Text = description, TextWrapping = TextWrapping.Wrap,
            Foreground = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray,
        });
        form.Children.Add(_fields);
        form.Children.Add(_error);

        _submit.Content = submitLabel;
        if (TryFindResource("PrimaryButton") is Style primary) _submit.Style = primary;
        _submit.Click += (_, _) =>
        {
            try { _error.Text = ""; submit(); }
            catch (Exception ex)
            {
                AppLog.Error("auth", $"Aksi gagal: {title}", ex);
                _error.Text = ex.Message;
            }
        };
        form.Children.Add(_submit);

        var exit = new Button { Content = "Tutup Aplikasi", Margin = new Thickness(0, 8, 0, 0) };
        if (TryFindResource("GhostButton") is Style ghost) exit.Style = ghost;
        exit.Click += (_, _) => Close();
        form.Children.Add(exit);

        var card = new Border
        {
            Child = form, Width = 420, Padding = new Thickness(32), Margin = new Thickness(20),
            Background = Brushes.White, CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        Content = new ScrollViewer { Content = card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) => _fields.Children.OfType<Control>().FirstOrDefault()?.Focus();
        Closing += (_, e) =>
        {
            if (DialogResult != true && !App.SkipClosePrompt && !ConfirmExit(this)) e.Cancel = true;
        };
    }

    internal T Field<T>(string label, T control) where T : FrameworkElement
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 14, 0, 5) };
        if (TryFindResource("FieldLabelText") is Style labelStyle) caption.Style = labelStyle;
        _fields.Children.Add(caption);
        _fields.Children.Add(control);
        return control;
    }

    internal static bool ConfirmExit(Window owner, string warning = "") =>
        AppMessageBox.Show(owner, warning + "Tutup aplikasi HeePOS?", "Tutup Aplikasi",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}
