using System.Windows.Input;
using HeePOS.Data;

namespace HeePOS.Infrastructure;

public enum ShortcutAction { FocusScan, PriceCheck, FocusCart, DiscountTransaction, Payment, RemoveItem }

/// <summary>
/// Shortcut keyboard layar Kasir. Disimpan di tabel settings sebagai teks seperti "F9" atau "Ctrl+B";
/// nilai yang kosong atau tidak sah dianggap bawaan.
/// </summary>
public sealed class Shortcuts
{
    private static readonly (ShortcutAction Action, string Setting, string Label, string Default)[] Table =
    [
        (ShortcutAction.FocusScan, "shortcut.focus_scan", "Ke kolom scan / cari barang", "F2"),
        (ShortcutAction.PriceCheck, "shortcut.price_check", "Cek harga", "F3"),
        (ShortcutAction.FocusCart, "shortcut.focus_cart", "Ke keranjang", "F4"),
        (ShortcutAction.DiscountTransaction, "shortcut.discount", "Diskon transaksi", "F6"),
        (ShortcutAction.Payment, "shortcut.payment", "Bayar", "F9"),
        (ShortcutAction.RemoveItem, "shortcut.remove_item", "Hapus barang di keranjang", "Delete"),
    ];

    private readonly Dictionary<ShortcutAction, string> _gestures;

    private Shortcuts(Dictionary<ShortcutAction, string> gestures) => _gestures = gestures;

    public static IReadOnlyList<ShortcutAction> Actions { get; } = Table.Select(t => t.Action).ToList();
    public static string LabelOf(ShortcutAction action) => Table.First(t => t.Action == action).Label;
    public static string DefaultOf(ShortcutAction action) => Table.First(t => t.Action == action).Default;
    public static Shortcuts Defaults { get; } = new(Table.ToDictionary(t => t.Action, t => t.Default));

    public string this[ShortcutAction action] => _gestures[action];

    public static Shortcuts Load(SettingsRepository settings)
    {
        var gestures = Table.ToDictionary(t => t.Action, t =>
        {
            var stored = settings.Get(t.Setting);
            return IsAllowed(stored) ? stored : t.Default;
        });
        // Data yang bentrok (mis. diubah manual) kembali ke bawaan seluruhnya.
        return gestures.Values.Distinct().Count() == gestures.Count ? new Shortcuts(gestures) : Defaults;
    }

    public static void Save(SettingsRepository settings, IReadOnlyDictionary<ShortcutAction, string> gestures)
    {
        foreach (var t in Table)
            if (!IsAllowed(gestures[t.Action]))
                throw new InvalidOperationException($"Shortcut \"{t.Label}\" tidak sah. Gunakan F1–F12, Delete, Insert, Home, End, PageUp, PageDown, atau Ctrl/Alt + huruf/angka.");
        var duplicate = Table.GroupBy(t => gestures[t.Action]).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Tombol {duplicate.Key} dipakai lebih dari sekali: {string.Join(", ", duplicate.Select(t => t.Label))}.");
        settings.SetMany(Table.Select(t => (t.Setting, (object)gestures[t.Action])).ToArray(), "Shortcut kasir diubah");
    }

    /// <summary>Teks gesture dari tombol yang ditekan, atau null bila tombol itu tidak boleh dipakai.</summary>
    public static string? FromKey(Key key, ModifierKeys modifiers)
    {
        var name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.F1 and <= Key.F12 => key.ToString(),
            >= Key.A and <= Key.Z => key.ToString(),
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            _ => null
        };
        if (name is null) return null;
        var prefix = (modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
            (modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") +
            (modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "");
        var gesture = prefix + name;
        return IsAllowed(gesture) ? gesture : null;
    }

    public static bool IsAllowed(string gesture)
    {
        if (string.IsNullOrEmpty(gesture)) return false;
        var parts = gesture.Split('+');
        var name = parts[^1];
        var modifiers = parts[..^1];
        if (modifiers.Any(m => m is not ("Ctrl" or "Alt" or "Shift")) || modifiers.Distinct().Count() != modifiers.Length) return false;
        // Alt+F4 menutup jendela.
        if (gesture == "Alt+F4") return false;
        if (name is "Delete" or "Insert" or "Home" or "End" or "PageUp" or "PageDown") return true;
        if (name.Length > 1)
            return name[0] == 'F' && int.TryParse(name[1..], out var f) && f is >= 1 and <= 12 && name == "F" + f;
        // Huruf/angka wajib dengan Ctrl atau Alt supaya ketikan dan scanner barcode tidak terganggu.
        if (!(char.IsAsciiDigit(name[0]) || char.IsAsciiLetterUpper(name[0]))) return false;
        if (!modifiers.Contains("Ctrl") && !modifiers.Contains("Alt")) return false;
        // Salin, tempel, potong, pilih semua, dan urungkan tetap milik kolom teks.
        return !(modifiers is ["Ctrl"] && name is "A" or "C" or "V" or "X" or "Z");
    }

    /// <summary>Aksi untuk tombol yang ditekan, atau null.</summary>
    public ShortcutAction? Match(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Delete/Home/End dkk. tanpa Ctrl/Alt tetap milik kolom teks yang sedang diisi.
        if (key is Key.Delete or Key.Insert or Key.Home or Key.End or Key.PageUp or Key.PageDown &&
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 &&
            Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
            return null;
        var gesture = FromKey(key, Keyboard.Modifiers);
        if (gesture is null) return null;
        foreach (var entry in _gestures)
            if (entry.Value == gesture) return entry.Key;
        return null;
    }
}
