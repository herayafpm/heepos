# Mendekripsi file kunci backup terenkripsi kata sandi (format HeePOS
# HEEPOS-BACKUP-KEY-AESGCM-1) menjadi file backup.key mentah 32 byte.
# Gunakan hanya di komputer tepercaya; hapus file mentah setelah restore.
param(
    [Parameter(Mandatory = $true)][string]$InputPath,
    [Parameter(Mandatory = $true)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$inputFull = [IO.Path]::GetFullPath($InputPath)
$outputFull = [IO.Path]::GetFullPath($OutputPath)
if (-not (Test-Path -LiteralPath $inputFull -PathType Leaf)) { throw "File kunci terenkripsi tidak ditemukan: $inputFull" }
if ([string]::Equals($inputFull, $outputFull, [StringComparison]::OrdinalIgnoreCase)) { throw 'Path keluaran tidak boleh sama dengan file masukan.' }
$directory = Split-Path -Parent $outputFull
if ($directory -and -not (Test-Path -LiteralPath $directory -PathType Container)) { throw "Folder keluaran tidak ditemukan: $directory" }
$secure = Read-Host -AsSecureString 'Kata sandi kunci backup'
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try { $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }

Add-Type -TypeDefinition @'
using System;
using System.Security.Cryptography;
using System.Text;
public static class HeePosBackupKeyDecrypt
{
    private static readonly byte[] Header = Encoding.ASCII.GetBytes("HEEPOS-BACKUP-KEY-AESGCM-1\n");
    public static byte[] Decrypt(byte[] fileBytes, string password)
    {
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("Kata sandi wajib diisi.");
        const int saltSize = 16, nonceSize = 12, tagSize = 16, keySize = 32;
        if (fileBytes.Length != Header.Length + saltSize + nonceSize + keySize + tagSize)
            throw new InvalidOperationException("File kunci backup terenkripsi tidak valid atau rusak.");
        for (var i = 0; i < Header.Length; i++)
            if (fileBytes[i] != Header[i]) throw new InvalidOperationException("File bukan kunci backup terenkripsi HeePOS.");
        var salt = new byte[saltSize];
        var nonce = new byte[nonceSize];
        var cipher = new byte[keySize];
        var tag = new byte[tagSize];
        Buffer.BlockCopy(fileBytes, Header.Length, salt, 0, saltSize);
        Buffer.BlockCopy(fileBytes, Header.Length + saltSize, nonce, 0, nonceSize);
        Buffer.BlockCopy(fileBytes, Header.Length + saltSize + nonceSize, cipher, 0, keySize);
        Buffer.BlockCopy(fileBytes, Header.Length + saltSize + nonceSize + keySize, tag, 0, tagSize);
        var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, 200000, HashAlgorithmName.SHA256, keySize);
        var plain = new byte[keySize];
        try
        {
            using (var aes = new AesGcm(derived, tagSize))
            {
                try { aes.Decrypt(nonce, cipher, tag, plain, Header); }
                catch (CryptographicException ex)
                {
                    CryptographicOperations.ZeroMemory(plain);
                    throw new InvalidOperationException("Kata sandi kunci backup salah atau file rusak.", ex);
                }
            }
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(derived); }
    }
}
'@
$plain = $null
$temp = $outputFull + '.tmp-' + [Guid]::NewGuid().ToString('N')
try {
    $bytes = [IO.File]::ReadAllBytes($inputFull)
    $plain = [HeePosBackupKeyDecrypt]::Decrypt($bytes, $password)
    [IO.File]::WriteAllBytes($temp, $plain)
    Move-Item -LiteralPath $temp -Destination $outputFull -Force
    Write-Host "Kunci backup mentah ditulis: $outputFull"
    Write-Host 'PERINGATAN: file mentah 32 byte ini tidak dilindungi DPAPI. Simpan di media aman dan hapus setelah restore.'
}
finally {
    if ($plain) { [Security.Cryptography.CryptographicOperations]::ZeroMemory($plain) }
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
}
