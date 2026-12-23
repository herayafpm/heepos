using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using HeePOS.ViewModels;

namespace HeePOS.Views;

/// <summary>
/// Layar kedua yang menghadap pelanggan: daftar belanja, total, dan QRIS. Hanya tampil bila
/// diaktifkan di Pengaturan dan Windows mendeteksi monitor kedua.
/// </summary>
public partial class CustomerDisplayWindow : Window
{
    private static CustomerDisplayWindow? _current;
    private INotifyCollectionChanged? _items;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public CustomerDisplayWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Watch();
        _clock.Tick += (_, _) => UpdateClock();
        Loaded += (_, _) => { UpdateClock(); _clock.Start(); };
        Closed += (_, _) =>
        {
            _clock.Stop();
            if (_items is not null) _items.CollectionChanged -= ScrollToLast;
            if (_current == this) _current = null;
        };
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var id = CultureInfo.GetCultureInfo("id-ID");
        ClockText.Text = now.ToString("HH:mm:ss", id);
        DateText.Text = now.ToString("dddd, dd MMMM yyyy", id);
    }

    /// <summary>Membuka, memperbarui, atau menutup layar pelanggan sesuai pengaturan dan monitor.</summary>
    public static void Sync(CashierViewModel viewModel, Window? owner)
    {
        if (!viewModel.CustomerDisplayEnabled || SecondMonitor() is not { } area)
        {
            _current?.Close();
            return;
        }
        if (_current is null)
        {
            var window = new CustomerDisplayWindow { Owner = owner };
            window.SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(window).Handle,
                IntPtr.Zero, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, SwpNoActivate | SwpNoZOrder);
            _current = window;
            window.Show();
        }
        _current.DataContext = viewModel;
    }

    private void Watch()
    {
        if (_items is not null) _items.CollectionChanged -= ScrollToLast;
        _items = (DataContext as CashierViewModel)?.Items;
        if (_items is not null) _items.CollectionChanged += ScrollToLast;
    }

    private void ScrollToLast(object? sender, NotifyCollectionChangedEventArgs e) => ItemsScroll.ScrollToEnd();

    private static Rect32? SecondMonitor()
    {
        Rect32? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info) && (info.Flags & PrimaryFlag) == 0) found ??= info.Monitor;
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private const uint PrimaryFlag = 1, SwpNoZOrder = 0x4, SwpNoActivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
