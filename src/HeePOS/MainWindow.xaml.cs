using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using HeePOS.Infrastructure;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS;

public partial class MainWindow : Window
{
    private static DateTime _lastActivityUtc = DateTime.UtcNow;
    private readonly DispatcherTimer _idleTimer;
    private bool _shown;
    private bool _lockInProgress;

    static MainWindow()
    {
        // Aktivitas di semua jendela aplikasi (termasuk dialog modal) dihitung,
        // sehingga dialog yang sedang dipakai tidak dianggap idle.
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, _) => _lastActivityUtc = DateTime.UtcNow));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent,
            new KeyEventHandler((_, _) => _lastActivityUtc = DateTime.UtcNow));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewTouchDownEvent,
            new EventHandler<TouchEventArgs>((_, _) => _lastActivityUtc = DateTime.UtcNow));
    }

    public MainWindow()
    {
        InitializeComponent();
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        _idleTimer.Tick += OnIdleTick;
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += (_, _) => _idleTimer.Stop();
    }

    /// <summary>Masuk (atau membuat akun pemilik pertama) sebelum jendela utama ditampilkan.</summary>
    internal bool SignIn()
    {
        if (OperatorSession.Configured) return RetailDialogs.Login(this);
        AppLog.Info("auth", "Belum ada akun operator; meminta pembuatan pemilik pertama.");
        return RetailDialogs.FirstOwner(this);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!App.IsApplicationProcess || App.SkipClosePrompt || !IsLoaded) return;
        var warning = DataContext is ViewModels.MainViewModel { Cashier.Items.Count: > 0 }
            ? "Keranjang tersimpan dan muncul lagi saat aplikasi dibuka.\n\n"
            : "";
        if (!AuthPage.ConfirmExit(this, warning)) e.Cancel = true;
    }

    private void OnIdleTick(object? sender, EventArgs e)
    {
        if (_lockInProgress || !IsVisible || !IsEnabled || HasOpenDialog() || OperatorSession.Current is null) return;
        if (DataContext is not ViewModels.MainViewModel vm) return;
        if (!IdleLockPolicy.ShouldLock(_lastActivityUtc, DateTime.UtcNow, vm.IdleLockTimeout)) return;
        LockSession(vm);
    }

    private bool HasOpenDialog()
        => OwnedWindows.OfType<Window>().Any(w => w.IsVisible && w is not Views.CustomerDisplayWindow);

    private void LockSession(ViewModels.MainViewModel vm)
    {
        _lockInProgress = true;
        try
        {
            AppLog.Info("auth", "Sesi operator dikunci otomatis karena tidak ada aktivitas.");
            OperatorSession.LockForIdle();
            var main = Application.Current.MainWindow ?? this;
            if (!RetailDialogs.Login(main))
            {
                main.Close();
                return;
            }
            _lastActivityUtc = DateTime.UtcNow;
            vm.RefreshAccess();
            vm.SelectedNav = vm.VisibleNavItems.FirstOrDefault(n => n.Title == "Kasir");
            vm.RefreshOperator();
        }
        finally
        {
            _lockInProgress = false;
        }
    }

    private void Sidebar_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (NavScroll is null) return;
        NavScroll.ScrollToVerticalOffset(NavScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep star-sized grids bounded so their rows and virtualized lists still scroll.
        // At small sizes the outer viewport exposes the complete workspace.
        SidebarColumn.Width = new GridLength(ActualWidth < 1100 ? 170 : 210);
        WorkspaceContent.Width = Math.Max(960, WorkspaceScroll.ActualWidth - 20);
        WorkspaceContent.Height = Math.Max(560, WorkspaceScroll.ActualHeight - 20);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_shown) return;
        _shown = true;
        if (!App.IsApplicationProcess) return;
        _lastActivityUtc = DateTime.UtcNow;
        _idleTimer.Start();
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.RefreshAccess();
            vm.RefreshOperator();
            if (vm.HasStartupMessage)
            {
                AppMessageBox.Show(this, vm.StartupMessage, "Backup",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            vm.PromptBackupKeyExport();
            vm.PromptOffsiteBackup();
        }
    }
}
