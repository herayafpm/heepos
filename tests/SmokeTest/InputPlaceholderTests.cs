using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HeePOS.Infrastructure;
using HeePOS.Views;

namespace SmokeTest;

internal static partial class Program
{
    /// <summary>Posisi kursor kosong harus sama dengan awal huruf placeholder pada tiap jenis input.</summary>
    private static void CheckInputPlaceholders()
    {
        var single = new HintBox { Hint = "Masukkan nama" };
        var large = new HintBox { Hint = "6 angka", FontSize = 18 };
        var multi = new HintBox { Hint = "Alamat", Height = 70, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top };
        var password = new PasswordBox();
        Placeholder.SetText(password, "Kata sandi");
        var date = new DatePicker();
        var choice = new ComboBox { ItemsSource = new[] { "A" } };
        var editable = new ComboBox { IsEditable = true, ItemsSource = new[] { "A" } };
        var panel = new StackPanel { Width = 300, Margin = new Thickness(10) };
        foreach (var control in new Control[] { single, large, multi, password, date, choice, editable }) panel.Children.Add(control);
        var window = new Window { Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false, Left = -2000 };
        window.Show();
        Pump();

        foreach (var (name, box) in new[] { ("tunggal", single), ("font besar", large), ("multi baris", multi) })
        {
            var caret = box.TranslatePoint(box.GetRectFromCharacterIndex(0).Location, panel);
            var hint = Part<TextBlock>(box, "InputPlaceholder");
            var start = hint.TranslatePoint(new Point(0, 0), panel);
            Check($"Kursor input {name} di awal placeholder", hint.IsVisible && Math.Abs(caret.X - start.X) <= 1 && Math.Abs(caret.Y - start.Y) <= 2,
                $"kursor={caret} placeholder={start}");
        }
        foreach (var (name, control) in new (string, Control)[] { ("kata sandi", password), ("tanggal", date), ("pilihan", choice), ("pilihan ketik", editable) })
            Check($"Placeholder input {name} tampil saat kosong", Shown(control), "tidak tampil");

        foreach (var (name, control, partName) in new (string, Control, string)[] { ("tanggal", date, "PART_TextBox"), ("pilihan ketik", editable, "PART_EditableTextBox") })
        {
            var box = Part<TextBox>(control, partName);
            var caret = box.TranslatePoint(box.GetRectFromCharacterIndex(0).Location, panel);
            var start = Part<TextBlock>(control, "InputPlaceholder").TranslatePoint(new Point(0, 0), panel);
            Check($"Kursor input {name} di awal placeholder", Math.Abs(caret.X - start.X) <= 1, $"kursor={caret} placeholder={start}");
        }
        var insets = new FrameworkElement[] { single, password, date, choice, editable }
            .Select(c => Part<TextBlock>(c, "InputPlaceholder").TranslatePoint(new Point(0, 0), panel).X).ToArray();
        Check("Jarak kiri placeholder seragam di semua jenis input", insets.Max() - insets.Min() <= 1, string.Join(", ", insets));
        password.Password = "rahasia1"; date.SelectedDate = new DateTime(2026, 1, 2); choice.SelectedIndex = 0; editable.Text = "B";
        Pump();
        foreach (var (name, control) in new (string, Control)[] { ("kata sandi", password), ("tanggal", date), ("pilihan", choice), ("pilihan ketik", editable) })
            Check($"Placeholder input {name} hilang saat terisi", !Shown(control), "masih tampil");
        var named = new ComboBox { ItemsSource = new[] { new { Label = "Dus isi 40" } }, DisplayMemberPath = "Label" };
        panel.Children.Add(named);
        named.SelectedIndex = 0;
        Pump();
        var shown = Find<TextBlock>(Part<ContentPresenter>(named, "ContentSite"), "")?.Text;
        Check("Pilihan tertutup menampilkan nama sesuai DisplayMemberPath", shown == "Dus isi 40", $"tampil={shown}");
        window.Close();

        static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static bool Shown(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock { Name: "InputPlaceholder", IsVisible: true, Text.Length: > 0 }) return true;
            if (Shown(child)) return true;
        }
        return false;
    }

    private static T Part<T>(DependencyObject root, string name) where T : FrameworkElement
        => Find<T>(root, name) ?? throw new InvalidOperationException($"{name} tidak ada");

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name) return match;
            if (Find<T>(child, name) is { } nested) return nested;
        }
        return null;
    }
}
