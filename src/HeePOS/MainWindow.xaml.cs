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
    private ViewModels.MainViewModel? _subscribedVm;
    private bool _cashierWindowMode;
    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private WindowState _savedWindowState = WindowState.Maximized;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;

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
        DataContextChanged += (_, _) => AttachViewModel();
        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            if (_subscribedVm is not null) _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        };
        AttachViewModel();
    }

    private void AttachViewModel()
    {
        if (_subscribedVm is not null) _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribedVm = DataContext as ViewModels.MainViewModel;
        if (_subscribedVm is not null) _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
        UpdateCashierLayout();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.MainViewModel.IsCashierActive) or nameof(ViewModels.MainViewModel.IsSidebarVisible))
            UpdateCashierLayout();
    }

    private void UpdateCashierLayout()
    {
        var vm = DataContext as ViewModels.MainViewModel;
        if (vm is null) return;
        if (vm.IsCashierActive && !_cashierWindowMode)
        {
            _savedWindowStyle = WindowStyle;
            _savedWindowState = WindowState;
            _savedResizeMode = ResizeMode;
            // Kembali ke Normal dulu agar perubahan WindowStyle tidak merusak status maximized.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _cashierWindowMode = true;
        }
        else if (!vm.IsCashierActive && _cashierWindowMode)
        {
            var state = _savedWindowState;
            WindowState = WindowState.Normal;
            WindowStyle = _savedWindowStyle;
            ResizeMode = _savedResizeMode;
            WindowState = state;
            _cashierWindowMode = false;
        }
        if (SidebarColumn is not null)
            SidebarColumn.Width = vm.IsSidebarVisible ? new GridLength(ActualWidth < 1100 ? 170 : 210) : new GridLength(0);
        UpdateWorkspaceDimensions();
    }

    private void UpdateWorkspaceDimensions()
    {
        if (WorkspaceScroll is null || WorkspaceContent is null) return;
        WorkspaceContent.Width = Math.Max(960, WorkspaceScroll.ActualWidth - 20);
        WorkspaceContent.Height = Math.Max(560, WorkspaceScroll.ActualHeight - 20);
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
        if (_lockInProgress || !IsVisible || OperatorSession.Current is null) return;
        if (DataContext is not ViewModels.MainViewModel vm) return;
        if (!IdleLockPolicy.ShouldLock(_lastActivityUtc, DateTime.UtcNow, vm.IdleLockTimeout)) return;
        if (CloseIdleDialogs() > 0)
        {
            // Tutup dialog modal lebih dulu; kunci sesi dilakukan pada tick berikutnya setelah
            // jendela utama kembali aktif (ShowDialog milik dialog sedang dibongkar).
            return;
        }
        if (!IsEnabled) return;
        LockSession(vm);
    }

    private int CloseIdleDialogs()
    {
        var dialogs = OwnedWindows.OfType<Window>()
            .Where(w => w.IsVisible && w is not Views.CustomerDisplayWindow)
            .ToList();
        foreach (var dialog in dialogs)
        {
            try { dialog.Close(); }
            catch (Exception ex) { AppLog.Warning("auth", "Gagal menutup dialog saat kunci idle: " + ex.Message); }
        }
        return dialogs.Count;
    }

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
        var vm = DataContext as ViewModels.MainViewModel;
        SidebarColumn.Width = vm?.IsSidebarVisible == false
            ? new GridLength(0)
            : new GridLength(ActualWidth < 1100 ? 170 : 210);
        UpdateWorkspaceDimensions();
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
            UpdateCashierLayout();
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
