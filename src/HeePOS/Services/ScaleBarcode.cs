using HeePOS.Data;

namespace HeePOS.Services;

public sealed record ScaleBarcodeData(string Plu, long Value, bool IsWeight, string Raw)
{
    public string ModeLabel => IsWeight ? "Berat (gram)" : "Harga (Rp)";
}

/// <summary>
/// EAN-13 scale barcode: prefix + PLU + 5 digit value + check digit.
/// The value is either the embedded selling price or the weight in grams,
/// selected by the scale.mode setting.
/// </summary>
public static class ScaleBarcode
{
    public const int DefaultValueDigits = 5;

    public static bool TryParse(string? text, SettingsRepository settings, out ScaleBarcodeData data)
    {
        data = default!;
        if (!settings.GetBool("scale.enabled", true)) return false;

        var raw = (text ?? "").Trim();
        if (raw.Length != 13 || !raw.All(char.IsDigit)) return false;
        if (!HasValidCheckDigit(raw)) return false;

        var prefix = (settings.Get("scale.prefix", "2") ?? "").Trim();
        if (prefix.Length is < 1 or > 3 || !prefix.All(char.IsDigit) || !raw.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        var valueDigits = int.TryParse(settings.Get("scale.value_digits", "5"), out var configured) &&
            configured is >= 4 and <= 6 ? configured : DefaultValueDigits;
        var pluLength = raw.Length - prefix.Length - valueDigits - 1;
        if (pluLength < 1) return false;

        var plu = raw.Substring(prefix.Length, pluLength);
        if (!long.TryParse(raw.AsSpan(prefix.Length + pluLength, valueDigits), out var value) || value <= 0)
            return false;

        var mode = (settings.Get("scale.mode", "price") ?? "price").Trim().ToLowerInvariant();
        var isWeight = mode is "weight" or "berat";
        data = new ScaleBarcodeData(plu, value, isWeight, raw);
        return true;
    }

    public static bool HasValidCheckDigit(string barcode)
    {
        if (barcode.Length != 13 || !barcode.All(char.IsDigit)) return false;
        var sum = 0;
        for (var index = 0; index < 12; index++)
        {
            var digit = barcode[index] - '0';
            sum += index % 2 == 0 ? digit : digit * 3;
        }
        var expected = (10 - sum % 10) % 10;
        return barcode[12] - '0' == expected;
    }
}
