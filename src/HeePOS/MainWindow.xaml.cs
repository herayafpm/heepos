using System.Windows;

namespace HeePOS;

public partial class MainWindow : Window
{
    private bool _shown;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_shown) return;
        _shown = true;

        if (DataContext is ViewModels.MainViewModel vm && vm.HasStartupMessage)
        {
            MessageBox.Show(this, vm.StartupMessage, "Backup Otomatis",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
