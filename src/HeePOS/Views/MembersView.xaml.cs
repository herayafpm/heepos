using System.Windows.Controls;
using System.Windows.Input;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class MembersView : UserControl
{
    public MembersView() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MembersViewModel vm && vm.EditCommand.CanExecute(null))
            vm.EditCommand.Execute(null);
    }
}
