using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HeePOS.Infrastructure;

/// <summary>
/// Lets text cells wrap instead of being cut off. <see cref="DataGridTextColumn"/> ignores implicit
/// TextBlock styles, so the element style is replaced on every column that still uses the default one.
/// </summary>
public static class GridText
{
    public static readonly DependencyProperty WrapProperty = DependencyProperty.RegisterAttached(
        "Wrap", typeof(bool), typeof(GridText), new PropertyMetadata(false, OnWrapChanged));

    public static void SetWrap(DependencyObject element, bool value) => element.SetValue(WrapProperty, value);
    public static bool GetWrap(DependencyObject element) => (bool)element.GetValue(WrapProperty);

    private const double HeaderChrome = 28; // padding kiri-kanan AppColumnHeader + garis

    private static readonly Style WrapStyle = CreateWrapStyle();

    private static Style CreateWrapStyle()
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Seal();
        return style;
    }

    private static void OnWrapChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.Loaded -= GridLoaded;
        if (e.NewValue is not true) return;
        grid.Loaded += GridLoaded;
        if (grid.IsLoaded) Apply(grid);
    }

    private static void GridLoaded(object sender, RoutedEventArgs e) => Apply((DataGrid)sender);

    private static void Apply(DataGrid grid)
    {
        foreach (var column in grid.Columns) FitHeader(grid, column);
        foreach (var column in grid.Columns.OfType<DataGridTextColumn>())
        {
            if (column.ElementStyle == DataGridTextColumn.DefaultElementStyle) column.ElementStyle = WrapStyle;
        }
    }

    // Judul kolom boleh turun baris, tetapi tidak boleh patah di tengah kata.
    private static void FitHeader(DataGrid grid, DataGridColumn column)
    {
        if (column.Header is not string header || header.Length == 0) return;
        var face = new Typeface(grid.FontFamily, grid.FontStyle, FontWeights.SemiBold, grid.FontStretch);
        var dpi = VisualTreeHelper.GetDpi(grid).PixelsPerDip;
        var longest = header.Split(' ').Max(word => new FormattedText(word, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, face, grid.FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace);
        column.MinWidth = Math.Max(column.MinWidth, Math.Ceiling(longest) + HeaderChrome);
    }
}
