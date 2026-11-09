using System.Globalization;

namespace HeePOS.Services;

public static class Money
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    public static string Format(long value) => "Rp " + value.ToString("N0", Id);

    public static string FormatShort(long value) => value.ToString("N0", Id);

    public static string FormatDecimal(decimal value) => value.ToString("N2", Id);

    public static bool TryParse(string? text, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Trim();
        if (cleaned.StartsWith("Rp", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned[2..].TrimStart();
        if (!System.Text.RegularExpressions.Regex.IsMatch(cleaned,
                @"\A(?:[0-9]+|[0-9]{1,3}(?:\.[0-9]{3})+)(?:,00)?\z")) return false;
        if (cleaned.EndsWith(",00", StringComparison.Ordinal)) cleaned = cleaned[..^3];
        return long.TryParse(cleaned.Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static long Round(decimal value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);

    public static long ParseOptional(string? text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (TryParse(text, out var value)) return value;
        throw new InvalidOperationException(label + " harus berupa bilangan rupiah/jumlah bulat yang tidak negatif.");
    }
}
