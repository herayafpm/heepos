using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HeePOS.Services;

/// <summary>
/// Menangani permintaan bantuan reset PIN. Aplikasi hanya membawa kunci publik;
/// token ditandatangani oleh alat PosSupportTool yang dipegang pembuat aplikasi.
/// </summary>
public sealed class SupportTokenService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string? _publicKeyPem;

    public SupportTokenService(string publicKeyPem) => _publicKeyPem = publicKeyPem;

    public SupportTokenService()
    {
        var overridePath = Environment.GetEnvironmentVariable("HEEPOS_SUPPORT_KEY");
        if (string.IsNullOrWhiteSpace(overridePath))
            overridePath = Environment.GetEnvironmentVariable("MINIMARKETPOS_SUPPORT_KEY");
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            _publicKeyPem = File.ReadAllText(overridePath);
            return;
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Resources", "support-public.pem"),
            Path.Combine(AppContext.BaseDirectory, "support-public.pem")
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            _publicKeyPem = File.ReadAllText(path);
            break;
        }
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_publicKeyPem);

    public static string CreateRequestCode(string installId, string nonce)
    {
        var json = JsonSerializer.Serialize(new { installId, nonce }, JsonOptions);
        return Base64UrlEncode(Encoding.UTF8.GetBytes(json));
    }

    public SupportTokenResult Verify(string token, string installId, string expectedNonce)
    {
        if (string.IsNullOrWhiteSpace(expectedNonce))
            return SupportTokenResult.Fail("Permintaan reset sudah dipakai atau tidak tersedia.");
        if (!IsConfigured)
            return SupportTokenResult.Fail("Kunci publik bantuan tidak ditemukan. Hubungi pembuat aplikasi.");

        token = (token ?? "").Trim();
        var parts = token.Split('.');
        if (parts.Length != 2)
            return SupportTokenResult.Fail("Token reset tidak valid.");

        byte[] payloadBytes;
        byte[] signature;
        try
        {
            payloadBytes = Base64UrlDecode(parts[0]);
            signature = Base64UrlDecode(parts[1]);
        }
        catch
        {
            return SupportTokenResult.Fail("Token reset tidak valid.");
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_publicKeyPem);
            if (!rsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                return SupportTokenResult.Fail("Tanda tangan token tidak cocok.");
        }
        catch (Exception)
        {
            return SupportTokenResult.Fail("Token reset tidak dapat diverifikasi.");
        }

        SupportTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SupportTokenPayload>(payloadBytes, JsonOptions);
        }
        catch
        {
            return SupportTokenResult.Fail("Isi token reset tidak valid.");
        }

        if (payload is null) return SupportTokenResult.Fail("Isi token reset tidak valid.");
        if (!string.Equals(payload.InstallId, installId, StringComparison.OrdinalIgnoreCase))
            return SupportTokenResult.Fail("Token ini bukan untuk instalasi aplikasi ini.");
        if (!string.Equals(payload.Nonce, expectedNonce, StringComparison.Ordinal))
            return SupportTokenResult.Fail("Token ini bukan untuk permintaan reset yang sedang aktif.");
        if (payload.Exp <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return SupportTokenResult.Fail("Token reset sudah kedaluwarsa. Buat permintaan baru.");

        return SupportTokenResult.Ok();
    }

    public static string Base64UrlEncode(byte[] data)
        => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }

    public sealed class SupportTokenPayload
    {
        public string InstallId { get; set; } = "";
        public string Nonce { get; set; } = "";
        public long Exp { get; set; }
    }
}

public sealed class SupportTokenResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";

    public static SupportTokenResult Ok() => new() { Success = true };
    public static SupportTokenResult Fail(string message) => new() { Success = false, Message = message };
}
