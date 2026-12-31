using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using QRCoder;
using ZXing;
using ZXing.Common;

namespace HeePOS.Services;

public sealed class QrisValidation
{
    public bool IsValid { get; init; }
    public bool IsDynamic { get; init; }
    public long? Amount { get; init; }
    public string Message { get; init; } = "";
    public string MerchantName { get; init; } = "";
    public string Payload { get; init; } = "";
}

/// <summary>Membaca payload QRIS (EMVCo TLV), mengubah nominal, dan membuat ulang QR.</summary>
public static class QrisService
{
    public static QrisValidation Validate(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return new QrisValidation { IsValid = false, Message = "Payload QRIS kosong." };

        payload = payload.Trim();
        if (payload.Length < 12)
            return new QrisValidation { IsValid = false, Message = "Payload QRIS terlalu pendek." };

        if (!TryParse(payload, out var tags, out var error))
            return new QrisValidation { IsValid = false, Message = error };

        if (!tags.TryGetValue("00", out var version) || version != "01")
            return new QrisValidation { IsValid = false, Message = "Payload bukan QRIS yang dikenali (tag 00)." };

        if (!tags.ContainsKey("63") || !tags.ContainsKey("26") && !tags.ContainsKey("51"))
            return new QrisValidation { IsValid = false, Message = "Payload tidak memuat informasi merchant QRIS." };

        var crc = ComputeCrc16(payload[..^4]);
        var expected = payload[^4..].ToUpperInvariant();
        if (!string.Equals(crc, expected, StringComparison.OrdinalIgnoreCase))
            return new QrisValidation { IsValid = false, Message = "Checksum QRIS tidak cocok. Pastikan gambar QR benar." };

        var name = tags.TryGetValue("59", out var merchant) ? merchant : "";
        var isDynamic = tags.TryGetValue("01", out var mode) && mode == "12";
        long? amount = null;
        if (tags.TryGetValue("54", out var amountText) && long.TryParse(amountText, out var parsedAmount))
            amount = parsedAmount;

        return new QrisValidation
        {
            IsValid = true,
            IsDynamic = isDynamic,
            Amount = amount,
            Message = isDynamic
                ? "QRIS valid, tetapi ini QR dinamis (sudah memuat nominal)."
                : "QRIS statis valid.",
            MerchantName = name,
            Payload = payload
        };
    }

    public static string? BuildWithAmount(string payload, long amount)
    {
        if (!TryParse(payload, out var tags, out _)) return null;
        tags["01"] = "12";
        tags["54"] = amount.ToString(CultureInfo.InvariantCulture);

        var hasCrc = tags.Remove("63");
        if (!hasCrc) return null;

        var body = BuildBody(tags);
        var crc = ComputeCrc16(body + "6304");
        return body + "6304" + crc;
    }

    public static byte[] GeneratePng(string payload, int pixelsPerModule = 8)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var qr = new PngByteQRCode(data);
        return qr.GetGraphic(pixelsPerModule);
    }

    public static string? DecodeFromFile(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return DecodeBitmap(image);
        }
        catch
        {
            return null;
        }
    }

    public static string? DecodeBitmap(BitmapSource source)
    {
        try
        {
            var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            var luminance = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = new DecodingOptions
                {
                    TryHarder = true,
                    PossibleFormats = new[] { BarcodeFormat.QR_CODE }
                }
            };
            return reader.Decode(luminance)?.Text;
        }
        catch
        {
            return null;
        }
    }

    public static string ComputeCrc16(string text)
    {
        var crc = 0xFFFF;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
        {
            crc ^= b << 8;
            for (var i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1;
            crc &= 0xFFFF;
        }
        return crc.ToString("X4");
    }

    private static bool TryParse(string payload, out Dictionary<string, string> tags, out string error)
    {
        tags = new Dictionary<string, string>(StringComparer.Ordinal);
        error = "";
        var index = 0;
        while (index < payload.Length)
        {
            if (index + 4 > payload.Length)
            {
                error = "Format TLV QRIS terpotong.";
                return false;
            }

            var id = payload.Substring(index, 2);
            if (!int.TryParse(payload.Substring(index + 2, 2), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var length) || length < 0)
            {
                error = "Panjang data QRIS tidak valid.";
                return false;
            }

            if (index + 4 + length > payload.Length)
            {
                error = "Panjang data QRIS melebihi isi.";
                return false;
            }

            tags[id] = payload.Substring(index + 4, length);
            index += 4 + length;
        }
        return true;
    }

    private static string BuildBody(Dictionary<string, string> tags)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var pair in tags.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            builder.Append(pair.Key);
            builder.Append(pair.Value.Length.ToString("00", CultureInfo.InvariantCulture));
            builder.Append(pair.Value);
        }
        return builder.ToString();
    }
}
