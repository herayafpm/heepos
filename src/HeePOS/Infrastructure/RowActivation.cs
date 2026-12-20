using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HeePOS.Infrastructure;

/// <summary>Opens a row by double click, Enter, or a button that is only enabled while a row is selected.</summary>
public static class RowActivation
{
    public static void Attach(DataGrid grid, ButtonBase button, Action open)
    {
        void Sync() => button.IsEnabled = grid.SelectedItem is not null;
        grid.SelectionChanged += (_, _) => Sync();
        grid.Loaded += (_, _) => Sync();
        Sync();
        button.Click += (_, _) => { if (grid.SelectedItem is not null) open(); };
        grid.MouseDoubleClick += (_, e) =>
        {
            // Header, scrollbar and empty-area double clicks must not open anything.
            for (var node = e.OriginalSource as DependencyObject; node is not null && node != grid;
                 node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            {
                if (node is not DataGridRow) continue;
                open();
                return;
            }
        };
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || grid.SelectedItem is null) return;
            e.Handled = true;
            open();
        };
    }
}
