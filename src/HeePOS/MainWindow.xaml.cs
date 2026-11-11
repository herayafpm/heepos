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

    private void UpdateOperator() => OperatorLabel.Text = OperatorSession.Current is { } op ? op.Name + " · " + op.Role : "Pemilik lokal";
    private void SwitchOperator_Click(object sender, RoutedEventArgs e) {
        if (DataContext is ViewModels.MainViewModel model && model.Cashier.Items.Count > 0) { MessageBox.Show(this, "Simpan atau selesaikan keranjang sebelum berganti operator."); return; }
        if (!OperatorSession.Configured) { MessageBox.Show(this,"Buat akun pemilik melalui Kelola Akun terlebih dahulu."); return; }
        OperatorSession.Logout();
        if (!RetailDialogs.Login(this)) { Close(); return; }
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.RefreshAccess();
            vm.SelectedNav = vm.NavItems.First(n => n.Title == "Kasir");
        }
        UpdateOperator();
    }
    private bool OwnerAccess() {
        var auth = new AuthService(new HeePOS.Data.SettingsRepository());
        if (!OperatorSession.IsOwner) { MessageBox.Show(this,"Masuk sebagai pemilik terlebih dahulu."); return false; }
        return !auth.PinEnabled || new PinDialog(auth) { Owner=this }.ShowDialog()==true;
    }
    private void Accounts_Click(object sender, RoutedEventArgs e) { if (DataContext is ViewModels.MainViewModel current && current.Cashier.Items.Count > 0) { MessageBox.Show(this,"Simpan atau selesaikan keranjang sebelum mengelola akun."); return; } if(OwnerAccess()) { RetailDialogs.Accounts(this); if(OperatorSession.Configured) SwitchOperator_Click(sender,e); } }
    private void Labels_Click(object sender, RoutedEventArgs e) => RetailDialogs.Labels(this);
    private void Pricing_Click(object sender, RoutedEventArgs e) { if(OwnerAccess()) RetailDialogs.Pricing(this); }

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
        UpdateOperator();

        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.RefreshAccess();
            if (vm.HasStartupMessage)
            {
                MessageBox.Show(this, vm.StartupMessage, "Backup Otomatis",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
