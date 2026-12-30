using System.Security.Cryptography;
using System.Text;

namespace HeePOS.Services;

/// <summary>Implementasi TOTP (RFC 6238) tanpa ketergantungan layanan online.</summary>
public static class TotpService
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string GenerateSecret(int bytes = 20)
    {
        var data = RandomNumberGenerator.GetBytes(bytes);
        return Base32Encode(data);
    }

    public static string Base32Encode(byte[] data)
    {
        var output = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = data[0], next = 1, bitsLeft = 8;
        while (bitsLeft > 0 || next < data.Length)
        {
            if (bitsLeft < 5)
            {
                if (next < data.Length)
                {
                    buffer <<= 8;
                    buffer |= data[next++] & 0xFF;
                    bitsLeft += 8;
                }
                else
                {
                    var pad = 5 - bitsLeft;
                    buffer <<= pad;
                    bitsLeft += pad;
                }
            }
            var index = (buffer >> (bitsLeft - 5)) & 0x1F;
            bitsLeft -= 5;
            output.Append(Alphabet[index]);
        }
        return output.ToString();
    }

    public static byte[] Base32Decode(string input)
    {
        input = input.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant().TrimEnd('=');
        var output = new List<byte>();
        int buffer = 0, bitsLeft = 0;
        foreach (var c in input)
        {
            var index = Alphabet.IndexOf(c);
            if (index < 0) throw new FormatException("Kode rahasia authenticator tidak valid.");
            buffer = (buffer << 5) | index;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }
        return output.ToArray();
    }

    public static string ComputeCode(string base32Secret, long step)
    {
        var key = Base32Decode(base32Secret);
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(step & 0xFF);
            step >>= 8;
        }

        using var hmac = new HMACSHA1(key);
        var hash = hmac.ComputeHash(counter.ToArray());
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
                     | ((hash[offset + 1] & 0xFF) << 16)
                     | ((hash[offset + 2] & 0xFF) << 8)
                     | (hash[offset + 3] & 0xFF);
        return (binary % 1_000_000).ToString("000000");
    }

    public static bool Verify(string? base32Secret, string? code, out long matchedStep)
    {
        matchedStep = 0;
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(code)) return false;
        code = new string(code.Where(char.IsDigit).ToArray());
        if (code.Length != 6) return false;

        var current = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var provided = System.Text.Encoding.ASCII.GetBytes(code);
        for (var drift = -1; drift <= 1; drift++)
        {
            var step = current + drift;
            var expected = System.Text.Encoding.ASCII.GetBytes(ComputeCode(base32Secret, step));
            if (CryptographicOperations.FixedTimeEquals(expected, provided))
            {
                matchedStep = step;
                return true;
            }
        }
        return false;
    }

    public static string BuildOtpUri(string issuer, string account, string secret)
    {
        return "otpauth://totp/" + Uri.EscapeDataString(issuer) + ":" + Uri.EscapeDataString(account)
               + "?secret=" + secret + "&issuer=" + Uri.EscapeDataString(issuer)
               + "&algorithm=SHA1&digits=6&period=30";
    }
}
