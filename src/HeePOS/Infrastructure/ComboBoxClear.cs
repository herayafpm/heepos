using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace HeePOS.Infrastructure;

/// <summary>
/// Mengosongkan pilihan ComboBox. Pilihan ketik selalu bisa dikosongkan; pilihan biasa hanya bila
/// IsEnabled dipasang, yaitu pilihan yang memang boleh kosong.
/// </summary>
public static class ComboBoxClear
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ComboBoxClear), new PropertyMetadata(false));

    /// <summary>Dipasang oleh tema untuk menangani tombol Delete/Backspace.</summary>
    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached(
        "Keys", typeof(bool), typeof(ComboBoxClear), new PropertyMetadata(false, OnKeysChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetKeys(DependencyObject element) => (bool)element.GetValue(KeysProperty);

    public static void SetKeys(DependencyObject element, bool value) => element.SetValue(KeysProperty, value);

    public static ICommand Command { get; } = new RelayCommand(parameter =>
    {
        if (parameter is ComboBox box) Clear(box);
    });

    public static void Clear(ComboBox box)
    {
        box.IsDropDownOpen = false;
        // SetCurrentValue menjaga binding yang sudah terpasang tetap hidup.
        box.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, -1);
        if (box.IsEditable)
        {
            box.SetCurrentValue(ComboBox.TextProperty, "");
            BindingOperations.GetBindingExpression(box, ComboBox.TextProperty)?.UpdateSource();
        }
        box.Focus();
    }

    private static void OnKeysChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ComboBox box) return;
        box.KeyDown -= OnKeyDown;
        if ((bool)e.NewValue) box.KeyDown += OnKeyDown;
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        var box = (ComboBox)sender;
        if (e.Key is not (Key.Delete or Key.Back) || box.IsEditable || !GetIsEnabled(box)) return;
        Clear(box);
        e.Handled = true;
    }
}
