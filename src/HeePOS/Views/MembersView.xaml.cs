using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

public partial class MembersView : UserControl
{
    public MembersView()
    {
        InitializeComponent();
        RowActivation.Attach(MemberGrid, ManageButton,
            () => DetailWindow.Open("Kelola Member", new MemberDetailView(), DataContext, 600, 720));
    }
}
