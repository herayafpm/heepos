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

    /// <summary>Izinkan tanda minus di depan, mis. untuk koreksi saldo kasbon.</summary>
    public static readonly DependencyProperty AllowNegativeProperty = DependencyProperty.RegisterAttached(
        "AllowNegative", typeof(bool), typeof(MoneyInput), new PropertyMetadata(false));

    /// <summary>Mengaktifkan format nominal pada input yang dibuat lewat kode.</summary>
    public static T Enable<T>(T box, bool allowNegative = false) where T : TextBox
    {
        box.SetValue(AllowNegativeProperty, allowNegative);
        SetIsEnabled(box, true);
        return box;
    }

    private static bool Negative(object sender) => (bool)((TextBox)sender).GetValue(AllowNegativeProperty);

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
        if (!e.Text.All(c => char.IsDigit(c) || (c == '-' && Negative(sender)))) e.Handled = true;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Hanya angka dan tombol navigasi/edit yang diizinkan.
        // Delete tepat di depan titik ribuan: lompati titiknya supaya angka berikutnya yang terhapus.
        var box = (TextBox)sender;
        if (e.Key == Key.Delete && box.SelectionLength == 0 && box.CaretIndex < box.Text.Length
            && box.Text[box.CaretIndex] == '.') box.CaretIndex++;

        if (e.Key >= Key.D0 && e.Key <= Key.D9) return;
        if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) return;
        if (e.Key is Key.Back or Key.Delete or Key.Left or Key.Right or Key.Home or Key.End
            or Key.Tab or Key.Enter or Key.Escape) return;
        if (e.Key is Key.OemMinus or Key.Subtract && Negative(sender)) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key is Key.A or Key.C or Key.V or Key.X)
            return;

        e.Handled = true;
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        var text = (e.SourceDataObject.GetData(DataFormats.UnicodeText) as string ?? "").Trim();
        var negative = text.StartsWith('-') && Negative(sender);
        if (!Services.Money.TryParse(negative ? text[1..] : text, out var amount))
        {
            e.CancelCommand();
            return;
        }

        if (sender is not TextBox box) return;
        var digits = (negative ? "-" : "") + amount.ToString(CultureInfo.InvariantCulture);
        box.Text = digits;
        box.CaretIndex = digits.Length;
        e.CancelCommand();
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        var box = (TextBox)sender;
        // Mengetik atau menghapus membuat titik lama salah letak (mis. "1.0000"), jadi titik itu
        // diabaikan. Teks yang masuk membawa titik sendiri tetap diperiksa ketat.
        var regroup = e.Changes.All(c => !box.Text.Substring(c.Offset, c.AddedLength).Contains('.'));
        FormatBox(box, regroup);
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e) => FormatBox((TextBox)sender);

    private static void FormatBox(TextBox box, bool regroup = false)
    {
        if (_updating) return;

        var original = box.Text ?? "";
        var caret = box.CaretIndex;
        var digitsBeforeCaret = original.Take(Math.Min(caret, original.Length)).Count(char.IsDigit);
        if (original.Length == 0) return;
        var negative = original.StartsWith('-') && Negative(box);
        var number = negative ? original[1..] : original;
        if (regroup) number = number.Replace(".", "");
        if (!Services.Money.TryParse(number, out var value)) return;
        var formatted = (negative ? "-" : "") + value.ToString("N0", Id);
        if (formatted == original) return;

        _updating = true;
        try
        {
            box.Text = formatted;
            var position = 0;
            var digitsSeen = 0;
            while (position < formatted.Length && digitsSeen < digitsBeforeCaret)
            {
                if (char.IsDigit(formatted[position])) digitsSeen++;
                position++;
            }
            box.CaretIndex = position;
        }
        finally { _updating = false; }
    }
}
