using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public sealed class TextReportWindow : Window
{
    public TextReportWindow(string title, string body, Action print)
    {
        Title = title; Width = 850; Height = 650; MinWidth = 450; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        var panel = new DockPanel { Margin = new Thickness(20), Background = Brushes.White };
        var heading = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,0,12) };
        DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
        var button = new Button { Content = "Cetak", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,6,0) };
        button.Click += (_,_) =>
        {
            try { print(); }
            catch (Exception ex)
            {
                AppLog.Error("report.print", title, ex);
                AppMessageBox.Show(this, ex.Message, "Cetak laporan");
            }
        };
        var pdfButton = new Button { Content = "Simpan PDF", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,0,0) };
        pdfButton.Click += (_,_) =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PDF (*.pdf)|*.pdf",
                FileName = string.Concat(title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".pdf"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                new ReceiptService(new SettingsRepository()).SaveReportPdf(title, body, dialog.FileName);
                AppMessageBox.Show(this, "PDF disimpan:\n" + dialog.FileName, "Simpan PDF",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppLog.Error("report.pdf", title, ex);
                AppMessageBox.Show(this, ex.Message, "Simpan PDF");
            }
        };
        var excelButton = new Button { Content = "Simpan Excel", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,6,0) };
        excelButton.Click += (_,_) =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                FileName = string.Concat(title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".xlsx"
            };
            if (dialog.ShowDialog(this) != true) return;
            var path = dialog.FileName;
            try
            {
                BackgroundOperationWindow.Run(this, "Ekspor Excel", (progress, cancellation) =>
                {
                    TextReportExcel.Write(path, title, body, cancellation, progress);
                    return true;
                });
                AppMessageBox.Show(this, "Excel disimpan:\n" + path, "Simpan Excel",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                AppMessageBox.Show(this, "Ekspor dibatalkan; file tujuan dan laporan sebelumnya tetap disimpan.",
                    "Simpan Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppLog.Error("report.excel", title, ex);
                AppMessageBox.Show(this, ex.Message, "Simpan Excel");
            }
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,0,0,12) };
        actions.Children.Add(button);
        actions.Children.Add(excelButton);
        actions.Children.Add(pdfButton);
        DockPanel.SetDock(actions, Dock.Top); panel.Children.Add(actions);
        panel.Children.Add(new TextBox { Text = body, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = panel;
    }
}

public sealed class MemberPointsWindow : Window
{
    private readonly long _memberId;
    private readonly DataGrid _grid = new() { IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, FontSize = 14 };
    private readonly Button _next = new() { Content = "Berikutnya" }, _previous = new() { Content = "Sebelumnya" };
    private readonly TextBlock _pageLabel = new() { Margin = new Thickness(12) };
    private int _page;
    public MemberPointsWindow(Member member)
    {
        _grid.SetResourceReference(StyleProperty, "AppDataGrid");
        _memberId = member.Id; Title = "Riwayat poin · " + member.Name; Width = 900; Height = 550;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        var panel = new DockPanel { Margin = new Thickness(20), Background = Brushes.White };
        var hint = new TextBlock { Text = "Retur/pembatalan membalik poin transaksi asal. Angka negatif membalik perolehan/penukaran. Saldo awal migrasi bukan riwayat sebelum migrasi.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) };
        DockPanel.SetDock(hint, Dock.Top); panel.Children.Add(hint);
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,12,0,0) };
        nav.Children.Add(_previous); nav.Children.Add(_pageLabel); nav.Children.Add(_next);
        DockPanel.SetDock(nav, Dock.Bottom); panel.Children.Add(nav);
        foreach (var col in new[] { ("Waktu", "CreatedAt"), ("Jenis", "Kind"), ("Referensi", "Reference"), ("Diperoleh", "Earned"), ("Ditukar", "Redeemed"), ("Saldo", "Balance") })
            _grid.Columns.Add(new DataGridTextColumn { Header = col.Item1, Binding = new System.Windows.Data.Binding(col.Item2) { StringFormat = col.Item2 == "CreatedAt" ? "dd/MM/yyyy HH:mm:ss" : null }, Width = new DataGridLength(col.Item2 == "CreatedAt" ? 165 : col.Item2 == "Reference" ? 200 : col.Item2 == "Kind" ? 155 : 90) });
        panel.Children.Add(_grid); Content = panel;
        _previous.Click += (_,_) => { _page--; Load(); }; _next.Click += (_,_) => { _page++; Load(); }; Load();
    }
    private void Load()
    {
        var rows = new MemberRepository().GetPointHistory(_memberId, _page * 100);
        _grid.ItemsSource = rows.Take(100).ToList(); _next.IsEnabled = rows.Count > 100; _previous.IsEnabled = _page > 0;
        _pageLabel.Text = $"Halaman {_page + 1}";
    }
}

public sealed class LoyaltyRulesWindow : Window
{
    public LoyaltyRulesWindow(SettingsRepository settings)
    {
        Title = "Aturan poin member"; Width = 470; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        Background = Brushes.White;
        var rules = LoyaltyRules.Read(settings);
        var panel = new StackPanel { Margin = new Thickness(24), Background = Brushes.White };
        var earn = MoneyInput.Enable(new HintBox { Hint = "Contoh: 10000", Text = rules.EarnEvery.ToString() }); var redeem = MoneyInput.Enable(new HintBox { Hint = "Contoh: 100", Text = rules.RedeemValue.ToString() });
        panel.Children.Add(new TextBlock { Text = "Belanja (Rp) untuk memperoleh 1 poin" }); panel.Children.Add(earn);
        panel.Children.Add(new TextBlock { Text = "Nilai potongan (Rp) per 1 poin", Margin = new Thickness(0,12,0,0) }); panel.Children.Add(redeem);
        panel.Children.Add(new TextBlock { Text = "Poin diperoleh dari total akhir termasuk pajak setelah diskon. Berlaku untuk transaksi baru; muat ulang kasir setelah perubahan. Saldo negatif tidak bisa ditukar.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,12) });
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick }; panel.Children.Add(error);
        var save = new Button { Content = "Simpan aturan", Margin = new Thickness(0,12,0,0) }; panel.Children.Add(save);
        save.Click += (_,_) => { try {
            if (!Money.TryParse(earn.Text, out var a) || !Money.TryParse(redeem.Text, out var b)) throw new InvalidOperationException("Isi nominal bulat positif.");
            LoyaltyRules.Save(settings, a, b); DialogResult = true;
        } catch(Exception ex) {
            AppLog.Error("loyalty.rules", "Gagal menyimpan aturan poin", ex);
            error.Text = ex.Message;
        } };
        Content = panel;
    }
}
