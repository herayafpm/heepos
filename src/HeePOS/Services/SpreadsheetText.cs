using System.Globalization;

namespace HeePOS.Services;

/// <summary>
/// Menetralkan teks dari database/impor agar tidak dieksekusi sebagai formula
/// saat dibuka di Excel/LibreOffice, sambil mempertahankan angka negatif valid.
/// </summary>
public static class SpreadsheetText
{
    public static string Safe(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var first = value[0];
        if (first == '-' && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out _))
            return value;
        return first is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
    }
}
