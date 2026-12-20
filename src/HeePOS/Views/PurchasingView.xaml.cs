using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

public partial class PurchasingView : UserControl
{
    public PurchasingView()
    {
        InitializeComponent();
        RowActivation.Attach(OrderGrid, OrderButton,
            () => DetailWindow.Open("Detail Purchase Order", new PurchaseOrderDetailView(), DataContext, 760, 640));
    }
}
