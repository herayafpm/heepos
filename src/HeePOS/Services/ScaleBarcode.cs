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
    public const string PricePerSetting = "scale.price_per";

    /// <summary>
    /// "kg": in Berat mode the product's selling price is per kilogram (any whole-rupiah
    /// price such as 92.500/kg) and each scanned label becomes one line whose price is
    /// the rounded value for the weighed grams. "gram" (default): price per gram.
    /// </summary>
    public static bool IsKgPricing(string? setting)
        => string.Equals((setting ?? "").Trim(), "kg", StringComparison.OrdinalIgnoreCase);

    public static long WeightLinePrice(long grams, long pricePerKg)
        => Money.Round(checked(grams * pricePerKg) / 1000m);

    public static bool IsGramUnit(string? unit)
        => (unit ?? "").Trim().ToLowerInvariant() is "gram" or "g";

    /// <summary>
    /// Price-mode label on a gram-based product: converts the embedded price back to the weight
    /// sold so stock is deducted in grams instead of one unit. <paramref name="sellPrice"/> is
    /// per gram, or per kilogram when <paramref name="kgPricing"/> is true. Returns 0 if invalid.
    /// </summary>
    public static long GramsForPrice(long price, long sellPrice, bool kgPricing)
    {
        if (price <= 0 || sellPrice <= 0) return 0;
        var grams = kgPricing ? checked(price * 1000m) / sellPrice : price / (decimal)sellPrice;
        return Money.Round(grams);
    }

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
