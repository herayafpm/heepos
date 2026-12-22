using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

/// <summary>Dialog hitung uang fisik per pecahan (tutup kas buta / serah terima shift).</summary>
public sealed class CashCountDialog : Window
{
    private readonly List<(CashDenomination Denomination, TextBox Box)> _rows = new();
    private readonly TextBlock _totalText = new() { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) };
    private readonly TextBox _recipientBox = new();
    private readonly TextBox _noteBox = new();

    public Dictionary<long, long> Counts { get; } = new();
    public string Recipient => _recipientBox.Text.Trim();
    public string Note => _noteBox.Text.Trim();
    public long Total { get; private set; }

    public CashCountDialog(string title, string hint, bool blind,
        IReadOnlyList<CashDenomination> denominations, bool askRecipient = false, string recipientLabel = "Operator penerima")
    {
        Title = title; Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(22) };
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Batal", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => { DialogResult = false; };
        var ok = new Button { Content = "Simpan Hitungan", MinWidth = 130 };
        ok.Click += (_, _) => Confirm();
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        footer.Children.Add(_totalText); footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 12) });
        if (askRecipient)
        {
            panel.Children.Add(new TextBlock { Text = recipientLabel, Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(_recipientBox);
        }
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        var rowIndex = 0;
        foreach (var denomination in denominations)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = $"{denomination.Label} ({(denomination.Kind == "coin" ? "koin" : "kertas")})", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
            var box = new TextBox { Text = "0", Margin = new Thickness(0, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Right };
            box.TextChanged += (_, _) => UpdateTotal();
            Grid.SetRow(label, rowIndex); Grid.SetColumn(label, 0);
            Grid.SetRow(box, rowIndex); Grid.SetColumn(box, 1);
            grid.Children.Add(label); grid.Children.Add(box);
            _rows.Add((denomination, box));
            rowIndex++;
        }
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "Catatan (opsional)", Margin = new Thickness(0, 12, 0, 4) });
        panel.Children.Add(_noteBox);
        if (blind)
            panel.Children.Add(new TextBlock { Text = "Hitungan bersifat buta: kas seharusnya tidak ditampilkan sebelum nominal disimpan.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) });
        root.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        UpdateTotal();
    }

    private void UpdateTotal()
    {
        var counts = new Dictionary<long, long>();
        foreach (var (denomination, box) in _rows)
        {
            if (!long.TryParse(box.Text.Trim(), out var qty) || qty < 0) qty = 0;
            if (qty > 0) counts[denomination.Value] = qty;
        }
        try
        {
            Total = CashCountService.Calculate(counts);
            _totalText.Text = "Total fisik: " + Money.Format(Total);
            _totalText.Foreground = Brushes.Black;
        }
        catch (Exception ex)
        {
            Total = 0;
            _totalText.Text = ex.Message;
            _totalText.Foreground = Brushes.Firebrick;
        }
    }

    private void Confirm()
    {
        try
        {
            Counts.Clear();
            foreach (var (denomination, box) in _rows)
            {
                if (!long.TryParse(box.Text.Trim(), out var qty) || qty < 0)
                    throw new InvalidOperationException($"Jumlah pecahan {denomination.Label} tidak valid.");
                if (qty > 0) Counts[denomination.Value] = qty;
            }
            Total = CashCountService.Calculate(Counts);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(this, ex.Message, "Hitung Kas", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
