using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using HeePOS.Infrastructure;
using HeePOS.ViewModels;

namespace HeePOS.Views;

/// <summary>
/// Isi popup pembayaran kasir. Enter sengaja tidak menyelesaikan transaksi, supaya scan barcode yang
/// tidak sengaja tidak tercatat sebagai uang diterima.
/// </summary>
public partial class CashierPaymentView : UserControl
{
    public CashierPaymentView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!CashBox.IsVisible) return;
            CashBox.Focus();
            CashBox.SelectAll();
        }));

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CashierViewModel viewModel || viewModel.Shortcuts.Match(e) != ShortcutAction.Payment) return;
        // Tombol yang ditahan sejak membuka popup tidak boleh langsung membayar.
        if (!e.IsRepeat && viewModel.CheckoutCommand.CanExecute(null)) viewModel.CheckoutCommand.Execute(null);
        e.Handled = true;
    }
}
