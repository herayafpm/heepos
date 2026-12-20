using System.Windows.Controls;
using System.Windows.Input;
using HeePOS.Infrastructure;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private void Shortcut_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Tab tetap berpindah kolom.
        if (e.Key == Key.Tab || sender is not TextBox { DataContext: ShortcutRow row }) return;
        e.Handled = true;
        var gesture = Shortcuts.FromKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        if (gesture is not null) row.Gesture = gesture;
    }
}
