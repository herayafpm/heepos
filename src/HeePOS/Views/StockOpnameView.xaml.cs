using System.Windows.Controls;
using System.Windows.Input;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class StockOpnameView : UserControl
{
    public StockOpnameView() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is StockOpnameViewModel vm && vm.DetailCommand.CanExecute(null))
            vm.DetailCommand.Execute(null);
    }
}
