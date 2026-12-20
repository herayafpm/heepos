using System.Windows;

namespace HeePOS.Infrastructure;

/// <summary>Picks the owner of a dialog, so a dialog opened from a popup stays above that popup.</summary>
public static class AppWindows
{
    public static Window? Owner
    {
        get
        {
            var app = Application.Current;
            if (app is null) return null;
            var windows = app.Windows.OfType<Window>().Where(w => w.IsVisible && w is not Views.CustomerDisplayWindow).ToList();
            return windows.LastOrDefault(w => w.IsActive)
                ?? windows.LastOrDefault(w => w is Views.DetailWindow)
                ?? app.MainWindow;
        }
    }
}
