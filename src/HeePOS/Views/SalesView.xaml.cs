using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

public partial class SalesView : UserControl
{
    public SalesView()
    {
        InitializeComponent();
        RowActivation.Attach(SalesGrid, DetailButton,
            () => DetailWindow.Open("Detail Transaksi", new SaleDetailView(), DataContext, 720, 680));
    }
}
