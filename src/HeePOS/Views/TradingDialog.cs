using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Views;

// Isi formulir operasional: badan yang bisa digulir dan area aksi/pesan salah yang tetap.
// Dipakai sebagai isi popup (TradingDialog) maupun halaman di menu samping.
internal sealed class FormPanel : UserControl, ViewModels.IRefreshable
{
    internal StackPanel Body { get; } = new();
    internal WrapPanel Actions { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    private readonly string _title;

    /// <summary>Memuat ulang data saat halaman dibuka dari menu.</summary>
    internal Action? Reload { get; set; }

    internal FormPanel(string title)
    {
        _title = title;
        var root = new DockPanel { Margin = new Thickness(22) };
        var footer = new StackPanel { Margin = new Thickness(0,12,0,0) };
        footer.Children.Add(_error); footer.Children.Add(Actions);
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    public void Refresh() => Run(() => Reload?.Invoke());

    // Aksi terakhir adalah aksi utama bila ada lebih dari satu.
    internal void MarkPrimary()
    {
        if (Actions.Children.Count > 1 && Actions.Children[^1] is Button last && TryFindResource("PrimaryButton") is Style primary)
            last.Style = primary;
    }

    internal void Hint(string text) => Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12), Foreground = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray });
    internal T Field<T>(string label, T control) where T : Control
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0,10,0,5), TextWrapping = TextWrapping.Wrap };
        if (TryFindResource("FieldLabelText") is Style labelStyle) caption.Style = labelStyle;
        Body.Children.Add(caption);
        control.HorizontalAlignment = HorizontalAlignment.Stretch; Body.Children.Add(control); return control;
    }
    internal void Action(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(8,12,0,0), MinWidth = 90 };
        button.Click += (_,_) => Run(action);
        Actions.Children.Add(button);
    }

    private void Run(Action action)
    {
        try { _error.Text = ""; action(); }
        catch (Exception ex)
        {
            AppLog.Error("dialog", $"Aksi gagal: {_title}", ex);
            _error.Text = ex.Message;
        }
    }
}

internal sealed class TradingDialog : Window
{
    private readonly FormPanel _form;
    internal StackPanel Body => _form.Body;
    internal WrapPanel Actions => _form.Actions;
    internal TradingDialog(string title, double width = 640, double height = 570)
    {
        Title = title; Width = width; Height = height; MinWidth = 420; MinHeight = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Brushes.White; FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        if (TryFindResource("TextBrush") is Brush text) Foreground = text;
        Content = _form = new FormPanel(title);
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _form.MarkPrimary();
    }
    internal void Hint(string text) => _form.Hint(text);
    internal T Field<T>(string label, T control) where T : Control => _form.Field(label, control);
    internal void Action(string label, Action action) => _form.Action(label, action);
    internal static string? AskText(string title, string label, string initial = "", string hint = "Ketik di sini")
    {
        var dialog = new TradingDialog(title, 490, 340) { Owner = AppWindows.Owner };
        var input = dialog.Field(label, new HintBox { Hint = hint, Text = initial, MaxLength = 150 });
        dialog.Action("Batal", () => dialog.DialogResult = false);
        dialog.Action("Simpan", () => { if (string.IsNullOrWhiteSpace(input.Text)) throw new InvalidOperationException("Isi nama terlebih dahulu."); dialog.DialogResult = true; });
        dialog.Loaded += (_,_) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    internal static HeldCart? PickCart()
    {
        var repo = new HeldCartRepository();
        var dialog = new TradingDialog("Keranjang tersimpan", 780, 570) { Owner = AppWindows.Owner };
        dialog.Hint("Harga, stok, dan poin diperiksa kembali saat dilanjutkan. Stok belum dikurangi. Keranjang tetap tersimpan sampai dibayar atau dihapus. Menampilkan maksimal 100 keranjang terbaru.");
        var list = dialog.Field("Pilih keranjang", new ListBox { DisplayMemberPath = "Summary", Height = 310 });
        void Load() { list.ItemsSource = repo.GetAll(); list.SelectedIndex = 0; }
        Load(); HeldCart? selected = null;
        dialog.Action("Hapus", () => {
            if (list.SelectedItem is not HeldCart cart) return;
            if (AppMessageBox.Show(dialog, $"Hapus keranjang {cart.Label}?", "Hapus keranjang", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(cart.Id, cart.Revision); Load();
        });
        dialog.Action("Tutup", () => dialog.DialogResult = false);
        dialog.Action("Lanjutkan", () => { selected = list.SelectedItem as HeldCart ?? throw new InvalidOperationException("Pilih keranjang."); dialog.DialogResult = true; });
        return dialog.ShowDialog() == true ? selected : null;
    }
}
