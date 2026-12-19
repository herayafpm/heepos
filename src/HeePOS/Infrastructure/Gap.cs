using System.Windows;
using System.Windows.Controls;

namespace HeePOS.Infrastructure;

/// <summary>
/// Gives a row of controls breathing room: <c>infra:Gap.Spacing="8"</c> on a WrapPanel/StackPanel
/// adds a right/bottom margin to every direct child that has no margin of its own.
/// </summary>
public static class Gap
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.RegisterAttached(
        "Spacing", typeof(double), typeof(Gap), new PropertyMetadata(0d, OnSpacingChanged));

    public static void SetSpacing(DependencyObject element, double value) => element.SetValue(SpacingProperty, value);
    public static double GetSpacing(DependencyObject element) => (double)element.GetValue(SpacingProperty);

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel panel) return;
        panel.Loaded -= PanelLoaded;
        panel.Loaded += PanelLoaded;
        if (panel.IsLoaded) Apply(panel);
    }

    private static void PanelLoaded(object sender, RoutedEventArgs e) => Apply((Panel)sender);

    private static void Apply(Panel panel)
    {
        var gap = GetSpacing(panel);
        if (gap <= 0) return;
        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement element || element is TextBlock) continue;
            if (element.ReadLocalValue(FrameworkElement.MarginProperty) != DependencyProperty.UnsetValue) continue;
            element.Margin = new Thickness(0, 0, gap, panel is WrapPanel ? gap : 0);
        }
    }
}
