using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>
/// Authenticated encryption for backup snapshots. New snapshots use the chunked
/// HEEPOS-BACKUP-2 container: each 1 MiB chunk is encrypted and authenticated
/// independently with AES-256-GCM, so large databases can be processed with a
/// fixed memory budget. The chunk index, length, final flag, header, and magic
/// are bound to the authentication tag, which rejects reordering, truncation,
/// and trailing data. Containers created by older versions (HEEPOS-BACKUP-1)
/// remain readable. Plaintext .db backups are still accepted by restore.
///
/// The 256-bit key lives next to the application data in backup.key. On Windows the
/// local copy is wrapped with DPAPI (CurrentUser) and bound to this user and machine;
/// use BackupKeyExport to write the raw portable key for backups and other computers.
/// Without the exported key encrypted snapshots cannot be recovered.
/// </summary>
public static class BackupCrypto
{
    private const string LegacyMagicText = "HEEPOS-BACKUP-1";
    private const string MagicText = "HEEPOS-BACKUP-2";
    private const int MagicLength = 15;
    private static readonly byte[] LegacyMagic = Encoding.ASCII.GetBytes(LegacyMagicText);
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes(MagicText);

    public const int ChunkSize = 1024 * 1024;
    private const int MinChunkSize = 4 * 1024;
    private const int MaxChunkSize = 16 * 1024 * 1024;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const string WrappedKeyHeaderText = "HEEPOS-BACKUP-KEY-DPAPI-1";
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] WrappedKeyHeader = Encoding.ASCII.GetBytes(WrappedKeyHeaderText + "\n");
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("HeePOS.BackupKey.v1");
    private const long MaxLegacyBytes = 512L * 1024 * 1024;
    private const int HeaderSize = MagicLength + NonceSize + 4;
    private const int FrameHeaderSize = 4 + 1;
    private const int AadSize = HeaderSize + 8 + 4 + 1;

    public static string KeyPath => Path.Combine(AppPaths.DataDirectory, "backup.key");

    public static bool HasKey => File.Exists(KeyPath);

    /// <summary>
    /// Terapkan ulang ACL ketat pada backup.key dan migrasikan kunci mentah lama
    /// menjadi salinan lokal terlindungi DPAPI. Mengembalikan true bila ACL berhasil.
    /// </summary>
    public static bool HardenExistingKey()
    {
        if (!HasKey) return false;
        try
        {
            var fileBytes = File.ReadAllBytes(KeyPath);
            if (fileBytes.Length == KeySize && OperatingSystem.IsWindows())
            {
                var rawKey = ReadKey(KeyPath);
                try
                {
                    WriteKeyAtomically(KeyPath, rawKey, overwrite: true);
                    try { File.SetAttributes(KeyPath, File.GetAttributes(KeyPath) | FileAttributes.Hidden); }
                    catch (Exception) { /* hidden is cosmetic */ }
                    AppLog.Info("security", "backup.key lokal dimigrasikan ke perlindungan DPAPI");
                }
                finally { CryptographicOperations.ZeroMemory(rawKey); }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warning("security", "Migrasi backup.key ke DPAPI gagal: " + ex.Message);
        }
        return ProtectKeyFile(KeyPath);
    }

    /// <summary>Membaca kunci mentah 32 byte (baik dari salinan DPAPI lokal maupun ekspor mentah).</summary>
    public static byte[] ReadRawKey(string? keyPath = null)
        => ReadKey(ResolveKeyPath(keyPath));

    /// <summary>Menulis kunci mentah ke file lokal dengan pembungkus DPAPI (Windows) + ACL ketat.</summary>
    public static void WriteProtectedKeyFile(string path, byte[] rawKey)
    {
        if (rawKey is null || rawKey.Length != KeySize)
            throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
        WriteKeyAtomically(path, rawKey, overwrite: true);
        try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); }
        catch (Exception) { /* hidden is cosmetic */ }
        ProtectKeyFile(path);
    }

    /// <summary>Hash pendek identitas kunci mentah; tidak membocorkan materi kunci.</summary>
    public static string GetKeyFingerprint(string? keyPath = null)
    {
        var key = ReadRawKey(keyPath);
        try { return Convert.ToHexString(SHA256.HashData(key))[..16].ToLowerInvariant(); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static string GetRawKeySql(string? keyPath = null)
        => "x'" + Convert.ToHexString(ReadKey(ResolveKeyPath(keyPath))).ToLowerInvariant() + "'";

    public static string GetOrCreateRawKeySql(string? keyPath = null)
        => "x'" + Convert.ToHexString(LoadOrCreateKey(keyPath)).ToLowerInvariant() + "'";

    private static string ResolveKeyPath(string? keyPath)
        => string.IsNullOrWhiteSpace(keyPath) ? KeyPath : keyPath;

    public static bool IsValidKeyFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var length = new FileInfo(path).Length;
            if (length != KeySize && length <= WrappedKeyHeader.Length) return false;
            var key = ReadKey(path);
            CryptographicOperations.ZeroMemory(key);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (CryptographicException) { return false; }
        catch (Win32Exception) { return false; }
    }

    /// <summary>Keep a supplied key for later restores when this PC has none yet.</summary>
    public static void ImportKeyIfMissing(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (IsValidKeyFile(KeyPath)) return;
        var key = ReadKey(path);
        Directory.CreateDirectory(AppPaths.DataDirectory);
        var replaceInvalid = File.Exists(KeyPath);
        try
        {
            WriteKeyAtomically(KeyPath, key, overwrite: replaceInvalid);
            try { File.SetAttributes(KeyPath, File.GetAttributes(KeyPath) | FileAttributes.Hidden); }
            catch (Exception) { /* hidden is cosmetic */ }
            ProtectKeyFile(KeyPath);
        }
        catch (IOException) when (IsValidKeyFile(KeyPath))
        {
            // Another process created a complete key first; keep it.
        }
    }

    public static bool IsEncrypted(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < MagicLength) return false;
            Span<byte> header = stackalloc byte[MagicLength];
            stream.ReadExactly(header);
            return header.SequenceEqual(Magic) || header.SequenceEqual(LegacyMagic);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void EncryptFile(string sourcePath, string destinationPath)
    {
        var key = LoadOrCreateKey();
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporary = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                EncryptChunked(input, output, key);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public static void EncryptBytesToFile(byte[] plaintext, string destinationPath)
    {
        var key = LoadOrCreateKey();
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporary = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new MemoryStream(plaintext, writable: false))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                EncryptChunked(input, output, key);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public static byte[] DecryptFileToBytes(string sourcePath, string? keyPath = null, int maxBytes = 256 * 1024 * 1024)
    {
        var keyFile = ResolveKeyPath(keyPath);
        if (!File.Exists(keyFile))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(keyPath)
                ? "Kunci backup tidak ditemukan. Salin file backup.key dari komputer asal ke folder data HeePOS."
                : "File kunci backup tidak ditemukan: " + keyPath);
        var key = ReadKey(keyFile);
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var prefix = new byte[MagicLength];
        ReadExactlyOrThrow(input, prefix, "Paket terenkripsi terpotong.");
        using var output = new MemoryStream();
        if (prefix.AsSpan().SequenceEqual(LegacyMagic))
        {
            DecryptLegacy(input, output, key);
        }
        else if (prefix.AsSpan().SequenceEqual(Magic))
        {
            var header = new byte[HeaderSize];
            prefix.CopyTo(header, 0);
            ReadExactlyOrThrow(input, header.AsSpan(MagicLength), "Paket terenkripsi terpotong.");
            DecryptChunked(input, output, key, header, maxBytes);
        }
        else
        {
            throw new InvalidDataException("File bukan paket terenkripsi HeePOS.");
        }
        if (output.Length > maxBytes)
            throw new InvalidDataException("Isi paket terenkripsi melebihi batas ukuran.");
        return output.ToArray();
    }

    public static void DecryptToFile(string sourcePath, string destinationPath)
        => DecryptToFile(sourcePath, destinationPath, null);

    public static void DecryptToFile(string sourcePath, string destinationPath, string? keyPath)
    {
        var keyFile = ResolveKeyPath(keyPath);
        if (!File.Exists(keyFile))
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(keyPath)
                ? "Kunci backup tidak ditemukan. Salin file backup.key dari komputer asal ke folder data HeePOS."
                : "File kunci backup tidak ditemukan: " + keyPath);
        }

        var key = ReadKey(keyFile);
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporary = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var prefix = new byte[MagicLength];
                ReadExactlyOrThrow(input, prefix, "Backup terenkripsi terpotong.");

                if (prefix.AsSpan().SequenceEqual(LegacyMagic))
                {
                    using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    DecryptLegacy(input, output, key);
                    output.Flush(flushToDisk: true);
                }
                else if (prefix.AsSpan().SequenceEqual(Magic))
                {
                    var header = new byte[HeaderSize];
                    prefix.CopyTo(header, 0);
                    ReadExactlyOrThrow(input, header.AsSpan(MagicLength), "Backup terenkripsi terpotong.");
                    using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    DecryptChunked(input, output, key, header);
                    output.Flush(flushToDisk: true);
                }
                else
                {
                    throw new InvalidDataException("File bukan backup terenkripsi HeePOS.");
                }
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private static void EncryptChunked(Stream input, Stream output, byte[] key)
    {
        var baseNonce = RandomNumberGenerator.GetBytes(NonceSize);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        baseNonce.CopyTo(header, MagicLength);
        BinaryPrimitives.WriteUInt32LittleEndian(
            header.AsSpan(MagicLength + NonceSize, sizeof(uint)), (uint)ChunkSize);
        output.Write(header);

        var readA = ArrayPool<byte>.Shared.Rent(ChunkSize);
        var readB = ArrayPool<byte>.Shared.Rent(ChunkSize);
        var cipher = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            using var gcm = new AesGcm(key, TagSize);
            var current = readA;
            var next = readB;
            var count = ReadAtMost(input, current, ChunkSize);
            if (count == 0)
            {
                WriteChunk(output, gcm, header, baseNonce, current.AsSpan(0, 0), 0, true, cipher);
                return;
            }

            long index = 0;
            while (true)
            {
                var nextCount = ReadAtMost(input, next, ChunkSize);
                var final = nextCount == 0;
                WriteChunk(output, gcm, header, baseNonce, current.AsSpan(0, count), index, final, cipher);
                if (final) break;
                (current, next) = (next, current);
                count = nextCount;
                index++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(readA);
            CryptographicOperations.ZeroMemory(readB);
            CryptographicOperations.ZeroMemory(cipher);
            ArrayPool<byte>.Shared.Return(readA);
            ArrayPool<byte>.Shared.Return(readB);
            ArrayPool<byte>.Shared.Return(cipher);
        }
    }

    private static void WriteChunk(
        Stream output,
        AesGcm gcm,
        byte[] header,
        ReadOnlySpan<byte> baseNonce,
        ReadOnlySpan<byte> plaintext,
        long index,
        bool final,
        byte[] cipherBuffer)
    {
        var length = plaintext.Length;
        var flags = final ? (byte)0x01 : (byte)0x00;
        Span<byte> frameHeader = stackalloc byte[FrameHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(frameHeader, (uint)length);
        frameHeader[4] = flags;

        Span<byte> nonce = stackalloc byte[NonceSize];
        DeriveNonce(baseNonce, index, nonce);
        Span<byte> tag = stackalloc byte[TagSize];
        Span<byte> aad = stackalloc byte[AadSize];
        BuildAad(header, index, length, flags, aad);

        var ciphertext = cipherBuffer.AsSpan(0, length);
        gcm.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        output.Write(frameHeader);
        output.Write(ciphertext);
        output.Write(tag);
    }

    private static void DecryptChunked(Stream input, Stream output, byte[] key, byte[] header, long maxOutputBytes = long.MaxValue)
    {
        var baseNonce = header.AsSpan(MagicLength, NonceSize);
        var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(
            header.AsSpan(MagicLength + NonceSize, sizeof(uint)));
        if (chunkSize < MinChunkSize || chunkSize > MaxChunkSize)
            throw new InvalidDataException("Ukuran blok backup terenkripsi tidak didukung.");

        var size = (int)chunkSize;
        var cipherBuffer = ArrayPool<byte>.Shared.Rent(size);
        var plainBuffer = ArrayPool<byte>.Shared.Rent(size);
        var frameHeader = new byte[FrameHeaderSize];
        var tag = new byte[TagSize];
        var nonce = new byte[NonceSize];
        var aad = new byte[AadSize];
        try
        {
            using var gcm = new AesGcm(key, TagSize);
            long index = 0;
            while (true)
            {
                var first = input.ReadByte();
                if (first < 0) throw new InvalidDataException("Backup terenkripsi terpotong.");
                frameHeader[0] = (byte)first;
                ReadExactlyOrThrow(input, frameHeader.AsSpan(1), "Backup terenkripsi terpotong.");

                var length = BinaryPrimitives.ReadUInt32LittleEndian(frameHeader.AsSpan(0, sizeof(uint)));
                var flags = frameHeader[4];
                if ((flags & ~0x01) != 0 || length > (uint)size)
                    throw new InvalidDataException("Struktur blok backup terenkripsi tidak valid.");
                if (length == 0 && (flags & 0x01) == 0)
                    throw new InvalidDataException("Struktur blok backup terenkripsi tidak valid.");

                var count = (int)length;
                var ciphertext = cipherBuffer.AsSpan(0, count);
                var plaintext = plainBuffer.AsSpan(0, count);
                ReadExactlyOrThrow(input, ciphertext, "Backup terenkripsi terpotong.");
                ReadExactlyOrThrow(input, tag, "Backup terenkripsi terpotong.");

                DeriveNonce(baseNonce, index, nonce);
                BuildAad(header, index, count, flags, aad);
                gcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);
                if (output.Length + count > maxOutputBytes)
                    throw new InvalidDataException("Isi paket terenkripsi melebihi batas ukuran.");
                output.Write(plaintext);
                CryptographicOperations.ZeroMemory(plaintext);

                if ((flags & 0x01) != 0)
                {
                    if (input.ReadByte() != -1)
                        throw new InvalidDataException("Backup terenkripsi memiliki data berlebih.");
                    return;
                }
                index++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cipherBuffer);
            CryptographicOperations.ZeroMemory(plainBuffer);
            ArrayPool<byte>.Shared.Return(cipherBuffer);
            ArrayPool<byte>.Shared.Return(plainBuffer);
        }
    }

    private static void DecryptLegacy(Stream input, Stream output, byte[] key)
    {
        var remaining = input.Length - input.Position;
        if (remaining < NonceSize + TagSize || remaining > MaxLegacyBytes)
            throw new InvalidDataException(remaining > MaxLegacyBytes
                ? "Backup format lama terlalu besar untuk didekripsi oleh versi ini."
                : "File bukan backup terenkripsi HeePOS.");
        var payload = new byte[(int)remaining];
        ReadExactlyOrThrow(input, payload, "Backup terenkripsi terpotong.");

        var nonce = payload.AsSpan(0, NonceSize);
        var tag = payload.AsSpan(NonceSize, TagSize);
        var ciphertext = payload.AsSpan(NonceSize + TagSize);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using (var gcm = new AesGcm(key, TagSize))
                gcm.Decrypt(nonce, ciphertext, tag, plaintext);
            output.Write(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static void DeriveNonce(ReadOnlySpan<byte> baseNonce, long index, Span<byte> destination)
    {
        baseNonce.CopyTo(destination);
        var value = (ulong)index;
        for (var i = 0; i < sizeof(ulong); i++)
            destination[NonceSize - sizeof(ulong) + i] ^= (byte)(value >> (8 * i));
    }

    private static void BuildAad(byte[] header, long index, int length, byte flags, Span<byte> destination)
    {
        header.CopyTo(destination);
        BinaryPrimitives.WriteInt64LittleEndian(destination[HeaderSize..], index);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[(HeaderSize + sizeof(long))..], (uint)length);
        destination[AadSize - 1] = flags;
    }

    private static int ReadAtMost(Stream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = stream.Read(buffer, total, count - total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static void ReadExactlyOrThrow(Stream stream, Span<byte> buffer, string message)
    {
        try
        {
            stream.ReadExactly(buffer);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException(message);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static byte[] LoadOrCreateKey(string? keyPath = null)
    {
        var path = ResolveKeyPath(keyPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (File.Exists(path)) return ReadKey(path);
            var key = RandomNumberGenerator.GetBytes(KeySize);
            try
            {
                WriteKeyAtomically(path, key, overwrite: false);
                try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); }
                catch (Exception) { /* hidden is cosmetic; encryption does not depend on it */ }
                ProtectKeyFile(path);
                return key;
            }
            catch (IOException) when (IsValidKeyFile(path))
            {
                // Another process won the race with a complete key; read its key instead.
            }
        }
        return ReadKey(path);
    }

    private static void WriteKeyAtomically(string path, byte[] key, bool overwrite)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var stored = EncodeKeyForLocalFile(key);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(stored);
                stream.Flush(flushToDisk: true);
            }
            if (!IsValidKeyFile(temp))
                throw new IOException("Ukuran kunci backup sementara tidak valid.");
            if (overwrite && File.Exists(full))
            {
                try
                {
                    var attributes = File.GetAttributes(full);
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.ReadOnly)) != 0)
                        File.SetAttributes(full, attributes & ~(FileAttributes.Hidden | FileAttributes.ReadOnly));
                }
                catch (Exception) { /* File.Move akan melaporkan kegagalan sebenarnya. */ }
            }
            File.Move(temp, full, overwrite);
            temp = "";
        }
        finally
        {
            if (!string.IsNullOrEmpty(temp)) TryDelete(temp);
        }
    }

    private static byte[] EncodeKeyForLocalFile(byte[] key)
    {
        if (!OperatingSystem.IsWindows()) return key;
        var blob = DpapiTransform(key, DpapiEntropy, protect: true);
        var wrapped = new byte[WrappedKeyHeader.Length + blob.Length];
        WrappedKeyHeader.CopyTo(wrapped, 0);
        blob.CopyTo(wrapped, WrappedKeyHeader.Length);
        CryptographicOperations.ZeroMemory(blob);
        return wrapped;
    }

    private static byte[] DecodeKey(byte[] data)
    {
        if (data.Length == KeySize) return data;
        if (data.Length > WrappedKeyHeader.Length &&
            data.AsSpan(0, WrappedKeyHeader.Length).SequenceEqual(WrappedKeyHeader))
        {
            if (!OperatingSystem.IsWindows())
                throw new InvalidOperationException("Kunci backup lokal dilindungi DPAPI Windows. Gunakan file backup.key hasil ekspor.");
            try
            {
                var blob = data.AsSpan(WrappedKeyHeader.Length).ToArray();
                var key = DpapiTransform(blob, DpapiEntropy, protect: false);
                if (key.Length != KeySize)
                {
                    CryptographicOperations.ZeroMemory(key);
                    throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
                }
                return key;
            }
            catch (Exception ex) when (ex is CryptographicException or Win32Exception or InvalidOperationException)
            {
                throw new InvalidOperationException(
                    "Kunci backup lokal dilindungi DPAPI dan tidak dapat dibuka di akun atau komputer ini. " +
                    "Gunakan file backup.key hasil ekspor dari komputer asal.", ex);
            }
        }
        throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
    }

    private static byte[] DpapiTransform(byte[] input, byte[] entropy, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        DataBlob output = default;
        try
        {
            var inputBlob = new DataBlob { cbData = input.Length, pbData = inputHandle.AddrOfPinnedObject() };
            var entropyBlob = new DataBlob { cbData = entropy.Length, pbData = entropyHandle.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref inputBlob, "HeePOS backup key", ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref inputBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (output.cbData <= 0 || output.pbData == IntPtr.Zero)
                throw new InvalidOperationException("DPAPI tidak mengembalikan data kunci.");
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            inputHandle.Free();
            entropyHandle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn, string? szDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn, IntPtr ppszDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static bool ProtectKeyFile(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var user = WindowsIdentity.GetCurrent().User;
            if (user is null) return false;

            var file = new FileInfo(path);
            var security = file.GetAccessControl(AccessControlSections.Access);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var existing = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToList();
            foreach (var rule in existing) security.RemoveAccessRuleSpecific(rule);
            security.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.Read | FileSystemRights.Write, AccessControlType.Allow));
            file.SetAccessControl(security);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning("security", "Pemeriksaan ACL backup.key gagal: " + ex.Message);
            return false;
        }
    }

    private static byte[] ReadKey(string path)
    {
        var key = DecodeKey(File.ReadAllBytes(path));
        if (key.Length != KeySize)
            throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
        return key;
    }
}
