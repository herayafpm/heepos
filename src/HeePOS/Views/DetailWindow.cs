using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

/// <summary>
/// Popup that shows the detail and actions of one list row. The content binds to the page's
/// view model, so the list behind it and the popup stay in step.
/// </summary>
public sealed class DetailWindow : Window
{
    public DetailWindow(string title, FrameworkElement content, object? dataContext, double width, double height)
    {
        Title = title;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(width, area.Width - 20);
        Height = Math.Min(height, area.Height - 20);
        MinWidth = Math.Min(480, Width);
        MinHeight = Math.Min(360, Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        if (TryFindResource("BackgroundBrush") is Brush background) Background = background;
        if (TryFindResource("TextBrush") is Brush text) Foreground = text;

        var root = new DockPanel { Margin = new Thickness(16) };
        var close = new Button
        {
            Content = "Tutup", IsCancel = true, MinWidth = 90,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0)
        };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        content.DataContext = dataContext;
        root.Children.Add(content);
        Content = root;
    }

    public static void Open(string title, FrameworkElement content, object? dataContext, double width, double height)
        => new DetailWindow(title, content, dataContext, width, height) { Owner = AppWindows.Owner }.ShowDialog();
}
