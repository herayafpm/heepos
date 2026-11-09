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
        var cleaned = new string(text.Where(char.IsDigit).ToArray());
        if (cleaned.Length == 0) return false;
        return long.TryParse(cleaned, out value);
    }

    public static long Round(decimal value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
}
