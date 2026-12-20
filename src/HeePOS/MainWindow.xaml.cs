using System.Windows;
using HeePOS.Infrastructure;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS;

public partial class MainWindow : Window
{
    private bool _shown;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += OnClosing;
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
