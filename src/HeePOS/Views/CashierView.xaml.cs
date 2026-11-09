using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        FocusScan();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null) ViewModel.FocusScanRequested = null;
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
            case Key.F9:
                if (ViewModel.CheckoutCommand.CanExecute(null))
                    ViewModel.CheckoutCommand.Execute(null);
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
