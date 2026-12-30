using System.Collections.ObjectModel;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class NavItem : ObservableObject
{
    public string Title { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public object ViewModel { get; init; } = null!;
    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

/// <summary>Grup menu dropdown di sidebar agar daftar menu tetap ringkas tanpa scroll.</summary>
public sealed class NavGroup : ObservableObject
{
    public string Title { get; init; } = "";
    public string Glyph { get; init; } = "";
    public ObservableCollection<NavItem> Items { get; } = new();
    public ObservableCollection<NavItem> VisibleItems { get; } = new();
    private bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly SettingsRepository _settings;
    private readonly BackupService _backup;
    private readonly BackupScheduler _backupScheduler;
    private readonly ReportExportScheduler _reportExportScheduler;
    private NavItem? _selectedNav;
    private string _statusMessage = "";
    private bool _statusIsWarning;
    private string _storeName = "";
    private string _startupMessage = "";
    private string _todayLabel = "";
    private string _syncStatusLabel = "";
    private bool _isCashierActive;
    private bool _isSidebarVisible = true;
    private readonly DispatcherTimer _clock;

    public MainViewModel() : this(startBackgroundServices: true) { }

    internal MainViewModel(bool startBackgroundServices)
    {
        _settings = new SettingsRepository();
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var reports = new ReportRepository();
        var suppliers = new SupplierRepository();
        var orders = new PurchaseOrderRepository();
        var opnames = new StockOpnameRepository();
        var members = new MemberRepository();
        var cash = new CashDrawerRepository();
        var auth = new AuthService(_settings);
        _backup = new BackupService(_settings);
        var receipt = new ReceiptService(_settings);
        var excel = new ExcelService(products);
        var dialogs = new DialogService(auth, receipt, _settings);

        Cashier = new CashierViewModel(products, sales, _settings, dialogs, members, cash);
        Products = new ProductsViewModel(products, excel, dialogs);
        Stock = new StockViewModel(products, dialogs);
        Purchasing = new PurchasingViewModel(suppliers, orders, products, dialogs, receipt);
        Opname = new StockOpnameViewModel(opnames, products, dialogs, receipt);
        Members = new MembersViewModel(members, dialogs, receipt);
        Sales = new SalesViewModel(sales, receipt, dialogs);
        Reports = new ReportsViewModel(reports, receipt, dialogs);
        CashDrawer = new CashDrawerViewModel(cash, dialogs);
        Dashboard = new DashboardViewModel(new DashboardRepository());
        Settings = new SettingsViewModel(_settings, auth, _backup, dialogs);

        Auth = auth;
        BackupNowCommand = new RelayCommand(BackupNow);
        SwitchOperatorCommand = new RelayCommand(SwitchOperator);
        ManageAccountsCommand = new RelayCommand(ManageAccounts);
        Settings.ManageAccountsCommand = ManageAccountsCommand;

        NavItems = new ObservableCollection<NavItem>
        {
            new() { Title = "Beranda", Glyph = "\uE80F", Subtitle = "Ringkasan toko hari ini", ViewModel = Dashboard },
            new() { Title = "Kasir", Glyph = "\uE7BF", Subtitle = "Scan, hitung, dan bayar", ViewModel = Cashier },
            new() { Title = "Produk", Glyph = "\uE8F1", Subtitle = "Kelola barang dan harga", ViewModel = Products },
            new() { Title = "Label Harga", Glyph = "\uE8EC", Subtitle = "Cetak label dan barcode", ViewModel = Views.RetailDialogs.LabelsPage() },
            new() { Title = "Grosir & Promo", Glyph = "\uE8AB", Subtitle = "Harga grosir dan promo", ViewModel = Views.RetailDialogs.PricingPage(auth) },
            new() { Title = "Stok", Glyph = "\uE7B8", Subtitle = "Stok masuk dan koreksi", ViewModel = Stock },
            new() { Title = "Pembelian", Glyph = "\uE8A5", Subtitle = "Pemasok dan purchase order", ViewModel = Purchasing },
            new() { Title = "Opname", Glyph = "\uE9D5", Subtitle = "Hitung stok fisik", ViewModel = Opname },
            new() { Title = "Member", Glyph = "\uE77B", Subtitle = "Pelanggan dan poin", ViewModel = Members },
            new() { Title = "Riwayat", Glyph = "\uE81C", Subtitle = "Transaksi dan retur", ViewModel = Sales },
            new() { Title = "Laporan", Glyph = "\uE9D2", Subtitle = "Penjualan dan laba", ViewModel = Reports },
            new() { Title = "Kas", Glyph = "\uE8C7", Subtitle = "Buka, tutup, dan selisih kas", ViewModel = CashDrawer },
            new() { Title = "Promo & Member", Glyph = "\uE8AB", Subtitle = "Voucher, gift card, tier member", ViewModel = Views.LocalFeaturePages.PromoPage(dialogs) },
            new() { Title = "Lokasi Stok", Glyph = "\uE80F", Subtitle = "Transfer stok dan harga pemasok", ViewModel = Views.LocalFeaturePages.StockNetworkPage(dialogs) },
            new() { Title = "Kedaluwarsa", Glyph = "\uE823", Subtitle = "Peringatan dan markdown batch", ViewModel = Views.LocalFeaturePages.ExpiryPage(dialogs) },
            new() { Title = "Data & Ekspor", Glyph = "\uE896", Subtitle = "Backup multi-tujuan dan impor/ekspor", ViewModel = Views.LocalFeaturePages.DataExchangePage(_settings, dialogs) },
            new() { Title = "Sinkronisasi", Glyph = "\uE895", Subtitle = "Host LAN dan terminal lokal", ViewModel = Views.LocalFeaturePages.SyncPage(_settings, dialogs) },
            new() { Title = "Pengaturan", Glyph = "\uE713", Subtitle = "Toko, akun, QRIS, backup", ViewModel = Settings }
        };

        SelectNavCommand = new RelayCommand(parameter =>
        {
            if (parameter is NavItem item) SelectedNav = item;
        });
        ToggleSidebarCommand = new RelayCommand(() => IsSidebarVisible = !IsSidebarVisible);
        var byTitle = NavItems.ToDictionary(n => n.Title);
        var inventaris = new NavGroup { Title = "Inventaris", Glyph = "\uE7B8" };
        foreach (var title in new[] { "Produk", "Stok", "Opname", "Kedaluwarsa", "Lokasi Stok" }) inventaris.Items.Add(byTitle[title]);
        var penjualan = new NavGroup { Title = "Penjualan", Glyph = "\uE8AB" };
        foreach (var title in new[] { "Member", "Promo & Member", "Grosir & Promo", "Label Harga" }) penjualan.Items.Add(byTitle[title]);
        var operasional = new NavGroup { Title = "Operasional", Glyph = "\uE895" };
        foreach (var title in new[] { "Pembelian", "Data & Ekspor", "Sinkronisasi" }) operasional.Items.Add(byTitle[title]);
        NavGroups.Add(inventaris); NavGroups.Add(penjualan); NavGroups.Add(operasional);
        NavRoots.Add(byTitle["Beranda"]); NavRoots.Add(byTitle["Kasir"]);
        NavRoots.Add(byTitle["Riwayat"]); NavRoots.Add(byTitle["Laporan"]); NavRoots.Add(byTitle["Kas"]);
        NavRoots.Add(inventaris); NavRoots.Add(penjualan); NavRoots.Add(operasional);
        NavRoots.Add(byTitle["Pengaturan"]);
        foreach (var group in NavGroups)
        {
            group.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(NavGroup.IsExpanded) || !group.IsExpanded) return;
                foreach (var other in NavGroups)
                    if (!ReferenceEquals(other, group)) other.IsExpanded = false;
            };
        }

        _storeName = _settings.StoreName;
        RefreshAccess();
        RefreshOperator();

        _backupScheduler = new BackupScheduler(_backup, _settings);
        _backupScheduler.BackupCompleted += result =>
        {
            StatusMessage = result.Message.Split('\n')[0];
            StatusIsWarning = result.Warning || !result.Success;
            _startupMessage = StatusIsWarning ? result.Message : "";
            OnPropertyChanged(nameof(StartupMessage)); OnPropertyChanged(nameof(HasStartupMessage));
        };
        _reportExportScheduler = new ReportExportScheduler(new ScheduledReportExportService(_settings));
        _reportExportScheduler.ExportCompleted += result =>
        {
            StatusMessage = result.Message.Split('\n')[0];
            StatusIsWarning = result.Warning || !result.Success;
            if (StatusIsWarning)
            {
                _startupMessage = result.Message;
                OnPropertyChanged(nameof(StartupMessage)); OnPropertyChanged(nameof(HasStartupMessage));
            }
        };
        _todayLabel = FormatToday();
        _clock = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clock.Tick += (_, _) => TodayLabel = FormatToday();

        if (!startBackgroundServices) return;

        _ = _backupScheduler.CheckNowAsync();
        _backupScheduler.Start();
        _ = _reportExportScheduler.CheckNowAsync();
        _reportExportScheduler.Start();
        _clock.Start();
        _syncStatusLabel = _settings.SyncMode switch
        {
            "host" => $"Host LAN • port {_settings.SyncHostPort}",
            "terminal" => "Terminal LAN • sinkron otomatis",
            _ => "Mode mandiri (lokal)"
        };
        SyncRuntime.StatusChanged += message =>
        {
            var app = System.Windows.Application.Current;
            if (app is null) return;
            app.Dispatcher.BeginInvoke(() =>
            {
                StatusMessage = message;
                SyncStatusLabel = message;
            });
        };
        SyncRuntime.Start(_settings);
        Task.Run(() =>
        {
            try
            {
                if (OperatorSession.IsManager) new ExpiryMarkdownService().ApplyDue();
            }
            catch (Exception ex) { AppLog.Warning("markdown", "Markdown kedaluwarsa otomatis gagal: " + ex.Message); }
        });

        var autoUseGitHub = _settings.UpdateUseGitHub;
        var autoRepository = _settings.UpdateGitHubRepository;
        var autoSource = _settings.UpdateSourceFolder;
        if (_settings.UpdateAutoCheck && (autoUseGitHub || !string.IsNullOrWhiteSpace(autoSource)))
        {
            Task.Run(() =>
            {
                var service = new UpdateService(_settings);
                return autoUseGitHub ? service.CheckGitHub(autoRepository) : service.Check(autoSource);
            }).ContinueWith(task =>
            {
                if (task.Status != TaskStatus.RanToCompletion) return;
                var result = task.Result;
                if (!result.Success || !result.Available) return;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    StatusMessage = $"Pembaruan {result.NewVersion} tersedia di Pengaturan → Tentang.";
                });
            });
        }
    }

    public CashierViewModel Cashier { get; }
    public ProductsViewModel Products { get; }
    public StockViewModel Stock { get; }
    public SalesViewModel Sales { get; }
    public ReportsViewModel Reports { get; }
    public PurchasingViewModel Purchasing { get; }
    public StockOpnameViewModel Opname { get; }
    public MembersViewModel Members { get; }
    public CashDrawerViewModel CashDrawer { get; }
    public DashboardViewModel Dashboard { get; }
    public SettingsViewModel Settings { get; }
    public AuthService Auth { get; }

    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<NavItem> VisibleNavItems { get; } = new();
    public ObservableCollection<NavGroup> NavGroups { get; } = new();
    public ObservableCollection<object> NavRoots { get; } = new();
    public ObservableCollection<object> VisibleNavRoots { get; } = new();
    public RelayCommand SelectNavCommand { get; }
    public RelayCommand ToggleSidebarCommand { get; }
    public RelayCommand BackupNowCommand { get; }
    public RelayCommand SwitchOperatorCommand { get; }
    public RelayCommand ManageAccountsCommand { get; }

    private static System.Windows.Window? Owner => AppWindows.Owner;

    public string OperatorLabel => OperatorSession.Current is { } op ? $"{op.Name} · {op.Role}" : "Pemilik lokal";

    public void RefreshOperator() => OnPropertyChanged(nameof(OperatorLabel));

    private bool RequireEmptyCart(string action)
    {
        if (Cashier.Items.Count == 0) return true;
        AppMessageBox.Show(Owner, $"Simpan atau selesaikan keranjang sebelum {action}.",
            "HeePOS", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        return false;
    }

    /// <summary>Owners are reminded at sign-in until backup.key has been exported.</summary>
    public void PromptBackupKeyExport()
    {
        try
        {
            if (!OperatorSession.IsOwner || !BackupCrypto.HasKey || BackupKeyExport.IsExported(_settings)) return;
            Views.BackupKeyWizard.Run(Owner, _settings, RequireOwnerAccess);
        }
        catch (Exception ex) { AppLog.Warning("security", "Pengingat ekspor kunci backup gagal: " + ex.Message); }
    }

    /// <summary>Reminds the owner to copy the newest backup to a USB drive when none was made recently.</summary>
    public void PromptOffsiteBackup()
    {
        try
        {
            if (!OperatorSession.IsOwner || !OffsiteBackup.IsDue(_settings, DateTime.Now)) return;
            var last = OffsiteBackup.LastCopy(_settings);
            var age = last is null ? "belum pernah" : $"terakhir {(DateTime.Now - last.Value).Days} hari lalu";
            var answer = AppMessageBox.Show(Owner,
                $"Backup {age} disalin ke USB atau komputer lain.\n\nBackup di komputer yang sama ikut hilang jika disk rusak, " +
                "terbakar, atau dicuri. Salin sekarang?\n\nPilih Tidak untuk diingatkan lagi besok.",
                "Pengingat Backup", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
            if (answer == System.Windows.MessageBoxResult.Yes) Settings.CopyBackupToExternal();
            else OffsiteBackup.Snooze(_settings, DateTime.Now);
        }
        catch (Exception ex) { AppLog.Warning("backup", "Pengingat salin backup gagal: " + ex.Message); }
    }

    private bool RequireOwnerAccess()
    {
        if (!OperatorSession.IsOwner)
        {
            AppMessageBox.Show(Owner, "Masuk sebagai pemilik terlebih dahulu.",
                "HeePOS", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return false;
        }
        if (!Auth.PinEnabled) return true;
        return new Views.PinDialog(Auth) { Owner = Owner }.ShowDialog() == true;
    }

    private void SwitchOperator()
    {
        if (!RequireEmptyCart("berganti operator")) return;
        if (!OperatorSession.Configured)
        {
            AppMessageBox.Show(Owner, "Buat akun pemilik di Pengaturan → Keamanan terlebih dahulu.",
                "HeePOS", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }
        OperatorSession.Logout();
        // Simpan rujukannya: selama halaman masuk tampil jendela utama tersembunyi, sehingga Owner kosong.
        var main = System.Windows.Application.Current.MainWindow ?? Owner!;
        if (!Views.RetailDialogs.Login(main)) { main.Close(); return; }
        RefreshAccess();
        SelectedNav = NavItems.FirstOrDefault(n => n.Title == "Kasir");
        RefreshOperator();
    }

    private void ManageAccounts()
    {
        if (!RequireEmptyCart("mengelola akun")) return;
        if (!OperatorSession.IsManager || OperatorSession.IsOwner && Auth.PinEnabled && new Views.PinDialog(Auth) { Owner = Owner }.ShowDialog() != true) return;
        Views.RetailDialogs.Accounts(Owner!);
        // Sesi tetap berjalan kecuali akun yang sedang dipakai berubah haknya.
        if (OperatorSession.Configured && !OperatorSession.RefreshCurrent()) SwitchOperator();
        else RefreshOperator();
    }

    public void RefreshAccess()
    {
        var current = _selectedNav;
        var allowed = OperatorSession.IsManager
            ? NavItems
            : NavItems.Where(n => n.Title is "Kasir" or "Riwayat" or "Kas" or "Label Harga");
        VisibleNavItems.Clear();
        foreach (var item in allowed) VisibleNavItems.Add(item);
        VisibleNavRoots.Clear();
        foreach (var root in NavRoots)
        {
            if (root is NavItem item)
            {
                if (VisibleNavItems.Contains(item)) VisibleNavRoots.Add(item);
            }
            else if (root is NavGroup group)
            {
                group.VisibleItems.Clear();
                foreach (var child in group.Items)
                    if (VisibleNavItems.Contains(child)) group.VisibleItems.Add(child);
                group.IsVisible = group.VisibleItems.Count > 0;
                if (!group.IsVisible) group.IsExpanded = false;
                else VisibleNavRoots.Add(group);
            }
        }

        if (current is not null && VisibleNavItems.Contains(current))
        {
            if (ReferenceEquals(_selectedNav, current))
            {
                SyncSelectedNavState(current);
                OnPropertyChanged(nameof(SelectedNav));
            }
            else
            {
                SelectedNav = current;
            }
        }
        else
        {
            SelectedNav = VisibleNavItems.FirstOrDefault();
        }
    }

    private void SyncSelectedNavState(NavItem? selected)
    {
        foreach (var item in NavItems) item.IsSelected = ReferenceEquals(item, selected);
        foreach (var group in NavGroups)
            group.IsExpanded = selected is not null && group.Items.Contains(selected);
    }

    public NavItem? SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (value is not null && !VisibleNavItems.Contains(value))
            {
                StatusMessage = "Halaman ini hanya tersedia untuk pemilik atau admin.";
                OnPropertyChanged(nameof(SelectedNav));
                return;
            }
            if (ReferenceEquals(_selectedNav, value)) return;
            if (!Set(ref _selectedNav, value)) return;
            SyncSelectedNavState(value);
            var cashierMode = value?.Title == "Kasir";
            IsCashierActive = cashierMode;
            IsSidebarVisible = !cashierMode;
            if (value?.ViewModel is IRefreshable refreshable) refreshable.Refresh();
            if (value?.ViewModel == Cashier) Cashier.Refresh();
            OnPropertyChanged(nameof(Current));
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(PageSubtitle));
            _storeName = _settings.StoreName;
            OnPropertyChanged(nameof(StoreName));
        }
    }

    public object? Current => SelectedNav?.ViewModel;
    public string PageTitle => SelectedNav?.Title ?? "";
    public string PageSubtitle => SelectedNav?.Subtitle ?? "";

    public string StoreName
    {
        get => _storeName;
        private set => Set(ref _storeName, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    public bool StatusIsWarning
    {
        get => _statusIsWarning;
        set => Set(ref _statusIsWarning, value);
    }

    public string StartupMessage => _startupMessage;
    public bool HasStartupMessage => !string.IsNullOrWhiteSpace(_startupMessage);

    public string AppVersion => AppInfo.Version;
    public string SyncStatusLabel { get => _syncStatusLabel; private set => Set(ref _syncStatusLabel, value); }
    public bool IsCashierActive { get => _isCashierActive; private set => Set(ref _isCashierActive, value); }
    public bool IsSidebarVisible { get => _isSidebarVisible; set => Set(ref _isSidebarVisible, value); }
    public TimeSpan IdleLockTimeout => IdleLockPolicy.Timeout(_settings);
    public string TodayLabel { get => _todayLabel; private set => Set(ref _todayLabel, value); }

    private static string FormatToday()
        => DateTime.Now.ToString("dddd, dd MMMM yyyy · HH:mm:ss");

    public void BackupOnExit()
    {
        try
        {
            SyncRuntime.Stop();
            _backupScheduler.Stop();
            _backupScheduler.RunOnExit();
        }
        catch (Exception ex)
        {
            AppLog.Error("backup", "Backup saat keluar gagal", ex);
        }
        try
        {
            _reportExportScheduler.Stop();
            _reportExportScheduler.RunOnExit();
        }
        catch (Exception ex)
        {
            AppLog.Error("report", "Ekspor laporan saat keluar gagal", ex);
        }
    }

    private void BackupNow()
    {
        if (!RequireOwnerAccess()) return;
        var result = Views.BackgroundOperationWindow.Run(AppWindows.Owner, "Backup Data",
            (progress, _) =>
            {
                progress.Report(new OperationProgress("Membuat dan memvalidasi backup..."));
                return _backup.BackupNow();
            }, allowCancellation: false);
        StatusMessage = result.Message.Split('\n')[0];
        StatusIsWarning = result.Warning || !result.Success;
        AppMessageBox.Show(result.Message, "Backup",
            System.Windows.MessageBoxButton.OK,
            result.Success ? System.Windows.MessageBoxImage.Information : System.Windows.MessageBoxImage.Warning);
    }
}
