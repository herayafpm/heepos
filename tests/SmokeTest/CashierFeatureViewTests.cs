using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using HeePOS.Views;

namespace SmokeTest;

internal static partial class Program
{
    /// <summary>Tombol favorit, popup cek harga, layar pelanggan, dan pengaturan pembulatan bisa dimuat.</summary>
    private static void CheckCashierFeatureViews()
    {
        var settings = new SettingsRepository();
        var products = new ProductRepository();
        var favorite = new Product { Barcode = "FAV-SMOKE", Name = "Es Batu Favorit", SellPrice = 1_500, IsStockless = true, IsFavorite = true };
        products.Save(favorite);
        new CartDraftRepository().Save(null);
        var cashier = new CashierViewModel(products, new SaleRepository(), settings,
            new DialogService(new AuthService(settings), new ReceiptService(settings), settings),
            new MemberRepository(), new CashDrawerRepository());
        cashier.Refresh();

        var view = new CashierView();
        var window = new Window { Content = view, DataContext = cashier, Width = 1200, Height = 700, Left = -3000, ShowInTaskbar = false };
        view.DataContext = cashier;
        window.Show();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var button = Descendants<Button>(view).FirstOrDefault(b => b.CommandParameter is Product p && p.Barcode == "FAV-SMOKE");
        Check("Tombol produk favorit tampil di Kasir", button is { IsVisible: true });
        button?.Command.Execute(button.CommandParameter);
        Check("Tombol favorit menambah barang jasa ke keranjang", cashier.Items.Count == 1 && cashier.Total == 1_500 && cashier.ItemCount == 1 && cashier.TotalQuantity == 1, cashier.Total.ToString());

        var display = new CustomerDisplayWindow { DataContext = cashier, Left = -3000, Width = 1280, Height = 720 };
        display.Show();
        display.UpdateLayout();
        Check("Layar pelanggan menampilkan belanjaan",
            Descendants<TextBlock>(display).Any(t => t.Text == "Es Batu Favorit"));
        Check("Layar pelanggan menampilkan total, jam, dan tanggal",
            Descendants<TextBlock>(display).Any(t => t.Text == Money.Format(cashier.Total)) &&
            Descendants<TextBlock>(display).Any(t => t.Name == "ClockText" && t.Text.Length > 0) &&
            Descendants<TextBlock>(display).Any(t => t.Name == "DateText" && t.Text.Length > 0));
        display.Close();

        var found = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var popup = Application.Current.Windows.OfType<DetailWindow>().Last();
            var scan = Descendants<TextBox>(popup).First();
            scan.Text = "FAV-SMOKE";
            scan.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(scan), 0, Key.Enter)
                { RoutedEvent = Keyboard.KeyDownEvent });
            popup.UpdateLayout();
            found = Descendants<TextBlock>(popup).Any(t => t.Text == "Es Batu Favorit");
            popup.Close();
        }));
        var before = cashier.Items[0].Qty;
        PriceCheckDialog.Open(cashier);
        Check("Cek harga menampilkan barang tanpa mengubah keranjang", found && cashier.Items.Count == 1 && cashier.Items[0].Qty == before);
        // Jendela Kasir menjadi pemilik dialog, seperti jendela utama di aplikasi.
        var previousMain = Application.Current.MainWindow;
        Application.Current.MainWindow = window;

        var carton = new Product { Barcode = "GDG-SMOKE", Name = "Mi Gudang", SellPrice = 3_000 };
        products.Save(carton);
        new ProductUnitRepository().Save(new ProductUnit { ProductId = carton.Id, Name = "dus", Barcode = "GDG-DUS", Factor = 40, SellPrice = 100_000 });
        var scanned = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var popup = Application.Current.Windows.OfType<Window>().Last(w => w.Title == "Terima Barang (Scan)");
            var scan = Descendants<TextBox>(popup).Last(t => t.MaxLength == 100);
            for (var i = 0; i < 2; i++)
            {
                scan.Text = "GDG-DUS";
                scan.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(scan), 0, Key.Enter)
                    { RoutedEvent = Keyboard.KeyDownEvent });
            }
            popup.UpdateLayout();
            scanned = Descendants<TextBlock>(popup).Any(t => t.Text == "80 pcs");
            Descendants<Button>(popup).First(b => Equals(b.Content, "Simpan penerimaan"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (popup.IsVisible) popup.Close();
        }));
        ReceiveGoodsDialog.Show(products, new DialogService(new AuthService(settings), new ReceiptService(settings), settings));
        Check("Terima barang: scan dus menambah stok sesuai isinya", scanned && products.GetById(carton.Id)!.Stock == 80,
            products.GetById(carton.Id)!.Stock.ToString());

        Application.Current.MainWindow = previousMain;
        window.Close();

        var settingsView = new DetailWindow("Uji", new SettingsView(), new object(), 900, 600) { Left = -3000, WindowStartupLocation = WindowStartupLocation.Manual };
        settingsView.Show();
        settingsView.UpdateLayout();
        Check("Halaman Pengaturan bisa dibuka", settingsView.IsVisible);
        settingsView.Close();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
