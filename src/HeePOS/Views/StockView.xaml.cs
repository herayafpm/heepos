using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

public partial class StockView : UserControl
{
    public StockView()
    {
        InitializeComponent();
        RowActivation.Attach(ProductGrid, DetailButton,
            () => DetailWindow.Open("Kelola Stok", new StockDetailView(), DataContext, 760, 620));
    }
}
