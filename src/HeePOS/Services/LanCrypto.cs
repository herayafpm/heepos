using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HeePOS.Services;

/// <summary>
/// Bingkai JSON terenkripsi AES-256-GCM untuk komunikasi LAN. Panjang frame 4 byte
/// big-endian, nonce 12 byte, ciphertext, lalu tag 16 byte. Kunci diturunkan dari
/// kode pasangan host dengan PBKDF2-SHA256.
/// </summary>
public static class LanCrypto
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MaxFrame = 16 * 1024 * 1024;
    private static readonly ConcurrentDictionary<string, byte[]> KeyCache = new();

    public static byte[] DeriveKey(string pairCode)
    {
        if (string.IsNullOrWhiteSpace(pairCode)) throw new InvalidOperationException("Kode pasangan LAN belum diatur.");
        var normalized = pairCode.Trim();
        return KeyCache.GetOrAdd(normalized, code =>
            Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(code),
                Encoding.UTF8.GetBytes("HeePOS-LAN-v1"), 100_000, HashAlgorithmName.SHA256, 32));
    }

    /// <summary>
    /// Kunci sesi per outlet: kode pasangan + kode outlet + rahasia outlet.
    /// Kunci ini terpisah dari kunci legacy berbasis kode pasangan saja sehingga
    /// terminal tanpa rahasia outlet tidak dapat mendekripsi bingkai outlet tersebut.
    /// </summary>
    public static byte[] DeriveKey(string pairCode, string outletCode, string outletSecret)
    {
        if (string.IsNullOrWhiteSpace(pairCode)) throw new InvalidOperationException("Kode pasangan LAN belum diatur.");
        if (string.IsNullOrWhiteSpace(outletCode)) throw new InvalidOperationException("Kode outlet LAN belum diatur.");
        if (string.IsNullOrWhiteSpace(outletSecret)) throw new InvalidOperationException("Rahasia outlet LAN belum diatur.");
        var code = pairCode.Trim();
        var outlet = outletCode.Trim().ToUpperInvariant();
        var secret = outletSecret.Trim();
        var secretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        return KeyCache.GetOrAdd("v2|" + code + "|" + outlet + "|" + secretHash, _ =>
            Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(code + "\n" + outlet + "\n" + secret),
                Encoding.UTF8.GetBytes("HeePOS-LAN-v2|" + outlet),
                100_000, HashAlgorithmName.SHA256, 32));
    }

    public static async Task SendAsync(Stream stream, string json, byte[] key, CancellationToken cancellation = default)
    {
        var plain = Encoding.UTF8.GetBytes(json);
        if (plain.Length > MaxFrame - NonceSize - TagSize) throw new InvalidOperationException("Pesan LAN terlalu besar.");
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plain, cipher, tag, null);
        var frame = new byte[4 + NonceSize + cipher.Length + TagSize];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, 4), frame.Length - 4);
        nonce.CopyTo(frame, 4);
        cipher.CopyTo(frame, 4 + NonceSize);
        tag.CopyTo(frame, 4 + NonceSize + cipher.Length);
        await stream.WriteAsync(frame, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    public static async Task<string> ReceiveAsync(Stream stream, byte[] key, CancellationToken cancellation = default)
    {
        var body = await ReadFrameBodyAsync(stream, cancellation).ConfigureAwait(false);
        if (!TryDecryptBody(body, key, out var plain))
            throw new InvalidDataException("Kode pasangan salah atau pesan LAN rusak.");
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>
    /// Membaca satu bingkai lalu mencoba mendekripsi dengan daftar kunci kandidat
    /// (kunci legacy dan kunci sesi per outlet). Mengembalikan JSON dan kunci yang cocok.
    /// </summary>
    public static async Task<(string Json, byte[] Key)> ReceiveAnyAsync(Stream stream,
        IReadOnlyList<byte[]> keys, CancellationToken cancellation = default)
    {
        if (keys is null || keys.Count == 0) throw new ArgumentException("Daftar kunci LAN kosong.", nameof(keys));
        var body = await ReadFrameBodyAsync(stream, cancellation).ConfigureAwait(false);
        foreach (var key in keys)
        {
            if (TryDecryptBody(body, key, out var plain))
                return (Encoding.UTF8.GetString(plain), key);
        }
        throw new InvalidDataException("Kode pasangan, rahasia outlet, atau pesan LAN salah/rusak.");
    }

    private static async Task<byte[]> ReadFrameBodyAsync(Stream stream, CancellationToken cancellation)
    {
        var header = new byte[4];
        await ReadExactAsync(stream, header, cancellation).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length < NonceSize + TagSize || length > MaxFrame)
            throw new InvalidDataException("Ukuran frame LAN tidak valid.");
        var body = new byte[length];
        await ReadExactAsync(stream, body, cancellation).ConfigureAwait(false);
        return body;
    }

    private static bool TryDecryptBody(byte[] body, byte[] key, out byte[] plain)
    {
        var nonce = body.AsSpan(0, NonceSize);
        var cipherLength = body.Length - NonceSize - TagSize;
        var cipher = body.AsSpan(NonceSize, cipherLength);
        var tag = body.AsSpan(NonceSize + cipherLength, TagSize);
        plain = new byte[cipherLength];
        using var aes = new AesGcm(key, TagSize);
        try
        {
            aes.Decrypt(nonce, cipher, tag, plain, null);
            return true;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plain);
            plain = Array.Empty<byte>();
            return false;
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellation)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellation).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Koneksi LAN ditutup.");
            offset += read;
        }
    }
}
