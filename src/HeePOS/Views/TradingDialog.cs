using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Views;

// Shared layout for operational forms: a scrollable body and a fixed action/error area.
internal sealed class TradingDialog : Window
{
    internal StackPanel Body { get; } = new();
    internal WrapPanel Actions { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    internal TradingDialog(string title, double width = 640, double height = 570)
    {
        Title = title; Width = width; Height = height; MinWidth = 420; MinHeight = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(22) };
        var footer = new StackPanel { Margin = new Thickness(0,12,0,0) };
        footer.Children.Add(_error); footer.Children.Add(Actions);
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
    internal void Hint(string text) => Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) });
    internal T Field<T>(string label, T control) where T : Control
    {
        Body.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0,8,0,4) });
        control.HorizontalAlignment = HorizontalAlignment.Stretch; Body.Children.Add(control); return control;
    }
    internal void Action(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(6,12,0,0) };
        button.Click += (_,_) =>
        {
            try { _error.Text = ""; action(); }
            catch (Exception ex)
            {
                AppLog.Error("dialog", $"Aksi gagal: {Title}", ex);
                _error.Text = ex.Message;
            }
        };
        Actions.Children.Add(button);
    }
    internal static string? AskText(string title, string label, string initial = "")
    {
        var dialog = new TradingDialog(title, 490, 340) { Owner = Application.Current.MainWindow };
        var input = dialog.Field(label, new TextBox { Text = initial, MaxLength = 150 });
        dialog.Action("Batal", () => dialog.DialogResult = false);
        dialog.Action("Simpan", () => { if (string.IsNullOrWhiteSpace(input.Text)) throw new InvalidOperationException("Isi nama terlebih dahulu."); dialog.DialogResult = true; });
        dialog.Loaded += (_,_) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    internal static HeldCart? PickCart()
    {
        var repo = new HeldCartRepository();
        var dialog = new TradingDialog("Keranjang tersimpan", 780, 570) { Owner = Application.Current.MainWindow };
        dialog.Hint("Harga, stok, dan poin diperiksa kembali saat dilanjutkan. Stok belum dikurangi. Keranjang tetap tersimpan sampai dibayar atau dihapus. Menampilkan maksimal 100 keranjang terbaru.");
        var list = dialog.Field("Pilih keranjang", new ListBox { DisplayMemberPath = "Summary", Height = 310 });
        void Load() { list.ItemsSource = repo.GetAll(); list.SelectedIndex = 0; }
        Load(); HeldCart? selected = null;
        dialog.Action("Hapus", () => {
            if (list.SelectedItem is not HeldCart cart) return;
            if (MessageBox.Show(dialog, $"Hapus keranjang {cart.Label}?", "Hapus keranjang", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            repo.Delete(cart.Id, cart.Revision); Load();
        });
        dialog.Action("Tutup", () => dialog.DialogResult = false);
        dialog.Action("Lanjutkan", () => { selected = list.SelectedItem as HeldCart ?? throw new InvalidOperationException("Pilih keranjang."); dialog.DialogResult = true; });
        return dialog.ShowDialog() == true ? selected : null;
    }
}
