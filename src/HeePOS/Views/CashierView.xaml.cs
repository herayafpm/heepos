using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HeePOS.Infrastructure;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class CashierView : UserControl
{
    public CashierView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private CashierViewModel? ViewModel => DataContext as CashierViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;
        ViewModel.FocusScanRequested = FocusScan;
        ViewModel.CommitCartRequested = CommitCart;
        ViewModel.PaymentRequested = OpenPayment;
        ViewModel.PriceCheckRequested = OpenPriceCheck;
        var viewModel = ViewModel;
        viewModel.DisplayRequested = () => CustomerDisplayWindow.Sync(viewModel, Window.GetWindow(this));
        viewModel.DisplayRequested();
        FocusScan();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null) { ViewModel.FocusScanRequested = null; ViewModel.CommitCartRequested = null; ViewModel.PaymentRequested = null; ViewModel.PriceCheckRequested = null; ViewModel.DisplayRequested = null; }
    }

    private void OpenPayment()
    {
        var viewModel = ViewModel;
        if (viewModel is null) return;
        var popup = new DetailWindow("Pembayaran", new CashierPaymentView(), viewModel, 520, 680)
        {
            Owner = AppWindows.Owner
        };
        // Popup ditutup sebelum dialog transaksi berhasil muncul.
        viewModel.SaleCompleted = popup.Close;
        try { popup.ShowDialog(); }
        finally { viewModel.SaleCompleted = null; }
        FocusScan();
    }

    private void OpenPriceCheck()
    {
        if (ViewModel is null) return;
        PriceCheckDialog.Open(ViewModel);
        FocusScan();
    }

    private bool CommitCart()
    {
        return CartGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
            CartGrid.CommitEdit(DataGridEditingUnit.Row, true) && !HasErrors(CartGrid);
    }

    private static bool HasErrors(DependencyObject node)
    {
        if (Validation.GetHasError(node)) return true;
        for (var i=0; i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            if (HasErrors(System.Windows.Media.VisualTreeHelper.GetChild(node,i))) return true;
        return false;
    }

    private void FocusScan()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            ScanBox.Focus();
            ScanBox.SelectAll();
        }));
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is null) return;

        switch (e.Key)
        {
            case Key.F2:
                FocusScan();
                e.Handled = true;
                break;
            case Key.F3:
                if (!e.IsRepeat) ViewModel.PriceCheckCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F9:
                if (!e.IsRepeat && ViewModel.OpenPaymentCommand.CanExecute(null))
                    ViewModel.OpenPaymentCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F6:
                if (ViewModel.DiscountTransactionCommand.CanExecute(null))
                    ViewModel.DiscountTransactionCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F4:
                CartGrid.Focus();
                e.Handled = true;
                break;
            case Key.Escape when ScanBox.IsKeyboardFocusWithin:
                ViewModel.ScanText = "";
                ViewModel.ShowSearchResults = false;
                e.Handled = true;
                break;
            case Key.Delete when Keyboard.FocusedElement is not TextBox:
                if (ViewModel.RemoveItemCommand.CanExecute(null))
                    ViewModel.RemoveItemCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void ScanBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel?.SubmitScan();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && SearchList.Items.Count > 0)
        {
            SearchList.Focus();
            SearchList.SelectedIndex = 0;
            e.Handled = true;
        }
    }

    private void SearchList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || ViewModel?.SelectedSearchResult is null) return;
        ViewModel.SubmitScan(); e.Handled = true;
    }

    private void SearchList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel?.SelectedSearchResult is not null)
        {
            ViewModel.AddProductCommand.Execute(null);
        }
    }
}
