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
        if (!OperatorSession.Configured)
        {
            AppLog.Info("auth", "Belum ada akun operator; meminta pembuatan pemilik pertama.");
            if (!RetailDialogs.FirstOwner(this)) { Close(); return; }
        }
        else if (!RetailDialogs.Login(this)) { Close(); return; }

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
