using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using HeePOS.Models;

namespace HeePOS.Views;

/// <summary>
/// Menjadikan ComboBox sebagai pilihan produk yang bisa dicari: ketik nama atau barcode, daftar
/// menyaring sendiri, dan Enter memilih barcode yang sama persis atau hasil teratas.
/// </summary>
internal static class ProductSearch
{
    /// <summary>Mengembalikan aksi muat ulang daftar yang mempertahankan pilihan.</summary>
    public static Action Attach(ComboBox box, Func<string, IReadOnlyList<Product>> find)
    {
        var query = "";
        var updating = false;
        box.IsEditable = true;
        box.IsTextSearchEnabled = false;
        box.StaysOpenOnEdit = true;
        TextSearch.SetTextPath(box, nameof(Product.Name));
        box.ItemsSource = find(query);

        void Show(IReadOnlyList<Product> items, Product? selected, string text)
        {
            updating = true;
            try
            {
                box.SelectedIndex = -1;
                box.ItemsSource = items;
                if (selected is null) box.Text = text;
                else box.SelectedItem = selected;
            }
            finally { updating = false; }
        }

        box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
        {
            if (updating || e.OriginalSource is not TextBox input) return;
            var text = input.Text;
            if (box.SelectedItem is Product current && current.Name == text) return;
            var caret = input.CaretIndex;
            query = text.Trim();
            var items = find(query);
            Show(items, null, text);
            input.CaretIndex = caret;
            if (!input.IsKeyboardFocused) return;
            box.IsDropDownOpen = text.Length > 0 && items.Count > 0;
            // WPF menyorot seluruh teks saat daftar dibuka; huruf berikutnya akan menimpanya.
            input.Select(caret, 0);
        }));

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (box.SelectedItem is null && query.Length > 0 && box.Items.Count > 0)
            {
                var items = box.Items.OfType<Product>().ToList();
                box.SelectedItem = items.FirstOrDefault(p => p.Barcode.Equals(query, StringComparison.OrdinalIgnoreCase)) ?? items[0];
            }
            else if (!box.IsDropDownOpen) return;
            box.IsDropDownOpen = false;
            e.Handled = true;
        };

        return () =>
        {
            var selected = box.SelectedItem as Product;
            var text = box.Text;
            if (selected is not null) query = "";
            var items = find(query);
            var match = items.FirstOrDefault(p => p.Id == selected?.Id);
            // Produk terpilih yang tidak ada lagi tidak boleh menyisakan namanya di kotak.
            Show(items, match, selected is null ? text : "");
        };
    }
}
