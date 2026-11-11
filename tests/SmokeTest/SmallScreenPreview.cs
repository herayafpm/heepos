using System.IO;
using System.Windows;
using System.Windows.Controls;
using HeePOS.Views;

namespace SmokeTest;
internal static partial class Program
{
    private static int RenderSmallScreens(string output)
    {
        Directory.CreateDirectory(output);
        var app = new HeePOS.App();
        app.InitializeComponent();
        foreach (var size in new[] { new Size(760, 420), new Size(1024, 768), new Size(1366, 768) })
        {
            foreach (var page in new[] { "cashier", "reports" })
            {
                var window = new HeePOS.MainWindow();
                FrameworkElement view = page == "cashier" ? new CashierView() : new ReportsView();
                window.DataContext = new { Current = view, PageTitle = "Laporan / Kasir", PageSubtitle = "Data sintetis untuk pemeriksaan tata letak", TodayLabel = "10 November 2026 14:00", StoreName = "Toko Uji", AppVersion = "1.2.8" };
                var root = (FrameworkElement)window.Content;
                RenderInventoryVisual(root, (int)size.Width, (int)size.Height, Path.Combine(output, $"{page}-{size.Width}.png"));
                var scroll = (ScrollViewer)window.FindName("WorkspaceScroll");
                scroll.ScrollToRightEnd(); scroll.ScrollToBottom(); root.UpdateLayout();
                RenderInventoryVisual(root, (int)size.Width, (int)size.Height, Path.Combine(output, $"{page}-{size.Width}-end.png"));
                Check($"Workspace {page} {size} bounded and reachable", double.IsFinite(view.ActualHeight) && view.ActualHeight >= 560 && scroll.ExtentWidth >= 960 && scroll.HorizontalOffset >= scroll.ScrollableWidth - 1);
                window.Close();
            }
        }
        return _failures == 0 ? 0 : 1;
    }
}
