using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HeePOS.Infrastructure;
using HeePOS.Views;

namespace SmokeTest;

internal static partial class Program
{
    /// <summary>Teks tabel turun baris, tombol detail mengikuti pilihan, dan isi jendela detail bisa dimuat.</summary>
    private static void CheckDetailViews()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { "A" } };
        var column = new DataGridTextColumn { Header = "Diterima", Width = 20 };
        grid.Columns.Add(column);
        GridText.SetWrap(grid, true);
        var button = new Button();
        RowActivation.Attach(grid, button, () => { });
        var window = new Window { Content = grid, Width = 300, Height = 200, ShowInTaskbar = false, Left = -2000 };
        window.Show();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        Check("Judul kolom sempit tidak patah di tengah kata", column.ActualWidth > 50, column.ActualWidth.ToString("0"));
        Check("Teks sel turun baris", column.ElementStyle.Setters.OfType<Setter>().Any(s => s.Property == TextBlock.TextWrappingProperty));
        Check("Tombol detail mati tanpa pilihan", !button.IsEnabled);
        grid.SelectedIndex = 0;
        Check("Tombol detail aktif saat baris dipilih", button.IsEnabled);
        window.Close();

        foreach (var view in new UserControl[] { new SaleDetailView(), new StockDetailView(), new PurchaseOrderDetailView(), new MemberDetailView(), new CashierPaymentView() })
        {
            var detail = new DetailWindow("Uji", view, new object(), 600, 500) { Left = -2000, WindowStartupLocation = WindowStartupLocation.Manual };
            detail.Show();
            detail.UpdateLayout();
            Check($"Jendela {view.GetType().Name} bisa dibuka", view.ActualWidth > 0);
            detail.Close();
        }
    }
}
