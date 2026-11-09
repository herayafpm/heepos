using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HeePOS.Infrastructure;

/// <summary>
/// Memformat input nominal rupiah dengan pemisah ribuan (titik) saat diketik.
/// Nilai tetap disimpan sebagai teks; parsing dilakukan oleh Money.TryParse.
/// </summary>
public static class MoneyInput
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private static bool _updating;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(MoneyInput), new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value)
        => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element)
        => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;

        if ((bool)e.NewValue)
        {
            box.PreviewTextInput += OnPreviewTextInput;
            box.PreviewKeyDown += OnPreviewKeyDown;
            box.TextChanged += OnTextChanged;
            box.LostFocus += OnLostFocus;
            DataObject.AddPastingHandler(box, OnPaste);
            FormatBox(box);
        }
        else
        {
            box.PreviewTextInput -= OnPreviewTextInput;
            box.PreviewKeyDown -= OnPreviewKeyDown;
            box.TextChanged -= OnTextChanged;
            box.LostFocus -= OnLostFocus;
            DataObject.RemovePastingHandler(box, OnPaste);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!e.Text.All(char.IsDigit)) e.Handled = true;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Hanya angka dan tombol navigasi/edit yang diizinkan.
        if (e.Key >= Key.D0 && e.Key <= Key.D9) return;
        if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) return;
        if (e.Key is Key.Back or Key.Delete or Key.Left or Key.Right or Key.Home or Key.End
            or Key.Tab or Key.Enter or Key.Escape) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key is Key.A or Key.C or Key.V or Key.X)
            return;

        e.Handled = true;
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        var text = e.SourceDataObject.GetData(DataFormats.UnicodeText) as string ?? "";
        var digits = new string(text.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
        {
            e.CancelCommand();
            return;
        }

        if (sender is not TextBox box) return;
        box.Text = digits;
        box.CaretIndex = digits.Length;
        e.CancelCommand();
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        FormatBox((TextBox)sender);
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e) => FormatBox((TextBox)sender);

    private static void FormatBox(TextBox box)
    {
        if (_updating) return;

        var original = box.Text ?? "";
        var caret = box.CaretIndex;
        var digitsBeforeCaret = original.Take(Math.Min(caret, original.Length)).Count(char.IsDigit);
        var digits = new string(original.Where(char.IsDigit).ToArray());

        if (digits.Length == 0)
        {
            if (original.Length > 0)
            {
                _updating = true;
                box.Text = "";
                box.CaretIndex = 0;
                _updating = false;
            }
            return;
        }

        if (digits.Length > 15) digits = digits[..15];
        if (!long.TryParse(digits, out var value)) return;

        var formatted = value.ToString("N0", Id);
        if (formatted == original) return;

        _updating = true;
        box.Text = formatted;

        var position = 0;
        var digitsSeen = 0;
        while (position < formatted.Length && digitsSeen < digitsBeforeCaret)
        {
            if (char.IsDigit(formatted[position])) digitsSeen++;
            position++;
        }
        box.CaretIndex = position;
        _updating = false;
    }
}
