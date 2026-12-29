using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Alat bantuan pembuat aplikasi untuk menerbitkan token reset PIN.
// Aplikasi hanya membawa kunci publik; kunci privat tetap di alat ini.

var argsMap = ParseArgs(args);
if (args.Length == 0 || argsMap.ContainsKey("help") || argsMap.ContainsKey("h"))
{
    Console.WriteLine("""
        HeePOS Support Tool

        Perintah:
          init --out <folder>        Membuat pasangan kunci RSA dan kunci publik.
          issue --key <folder> --request <kode> [--hours 24]
                                     Menerbitkan token reset sekali pakai.

        --out wajib diisi dan harus berada di luar folder repo Git. Kunci privat
        yang sudah ada tidak akan ditimpa. Simpan di tempat aman dan jangan dibagikan.
        """);
    return 0;
}

var command = args[0].ToLowerInvariant();
try
{
    if (command == "init")
    {
        var outArg = argsMap.GetValueOrDefault("out")
                     ?? throw new ArgumentException("Parameter --out wajib diisi dengan folder di luar repo.");
        var outDir = Path.GetFullPath(outArg);
        if (IsInsideGitWorkTree(outDir))
            throw new InvalidOperationException("Folder kunci privat tidak boleh berada di dalam repo Git: " + outDir);

        var privatePath = Path.Combine(outDir, "support-key.private.pem");
        var publicPath = Path.Combine(outDir, "support-public.pem");
        if (File.Exists(privatePath) || File.Exists(publicPath))
            throw new IOException("Kunci sudah ada dan tidak akan ditimpa: " + outDir);

        Directory.CreateDirectory(outDir);
        using var rsa = RSA.Create(2048);
        var privatePem = rsa.ExportPkcs8PrivateKeyPem();
        var publicPem = rsa.ExportSubjectPublicKeyInfoPem();

        WriteNewFile(privatePath, privatePem);
        RestrictPrivateFileAcl(privatePath);
        WriteNewFile(publicPath, publicPem);

        Console.WriteLine("Kunci dibuat:");
        Console.WriteLine("  Privat : " + privatePath);
        Console.WriteLine("  Publik : " + publicPath);
        Console.WriteLine();
        Console.WriteLine("Salin support-public.pem ke folder Resources aplikasi.");
        Console.WriteLine("JANGAN pernah membagikan atau menyimpan kunci privat di folder repo.");
        Console.WriteLine("Cadangkan kunci privat ke penyimpanan terenkripsi terpisah.");
        return 0;
    }

    if (command == "issue")
    {
        var keyDir = Path.GetFullPath(argsMap.GetValueOrDefault("key")
                     ?? throw new ArgumentException("Parameter --key wajib diisi."));
        var requestCode = argsMap.GetValueOrDefault("request")
                          ?? throw new ArgumentException("Parameter --request wajib diisi.");
        var hours = int.TryParse(argsMap.GetValueOrDefault("hours", "24"), out var h) ? Math.Clamp(h, 1, 168) : 24;

        var privateKeyPath = Path.Combine(keyDir, "support-key.private.pem");
        if (IsInsideGitWorkTree(privateKeyPath))
            throw new InvalidOperationException("Kunci privat tidak boleh berada di dalam repo Git: " + privateKeyPath);
        if (!File.Exists(privateKeyPath))
            throw new FileNotFoundException("Kunci privat tidak ditemukan: " + privateKeyPath);

        byte[] requestBytes;
        try
        {
            requestBytes = Base64UrlDecode(requestCode.Trim());
        }
        catch
        {
            throw new InvalidOperationException("Kode permintaan tidak valid. Pastikan disalin lengkap.");
        }

        using var requestDoc = JsonDocument.Parse(requestBytes);
        var installId = requestDoc.RootElement.GetProperty("installId").GetString() ?? "";
        var nonce = requestDoc.RootElement.GetProperty("nonce").GetString() ?? "";
        if (installId.Length == 0 || nonce.Length == 0)
            throw new InvalidOperationException("Kode permintaan tidak memuat data instalasi.");

        var payload = new
        {
            installId,
            nonce,
            exp = DateTimeOffset.UtcNow.AddHours(hours).ToUnixTimeSeconds()
        };
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privateKeyPath));
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);

        var token = Base64UrlEncode(payloadBytes) + "." + Base64UrlEncode(signature);

        Console.WriteLine();
        Console.WriteLine("Kode permintaan : " + installId[..Math.Min(8, installId.Length)] + "...");
        Console.WriteLine("Berlaku sampai  : " + DateTime.Now.AddHours(hours).ToString("dd/MM/yyyy HH:mm"));
        Console.WriteLine();
        Console.WriteLine("TOKEN RESET (kirimkan ke pemilik):");
        Console.WriteLine();
        Console.WriteLine(token);
        Console.WriteLine();
        return 0;
    }

    Console.Error.WriteLine("Perintah tidak dikenal: " + command);
    return 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine("Gagal: " + ex.Message);
    return 1;
}

static void WriteNewFile(string path, string content)
{
    var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    stream.Write(bytes);
}

static void RestrictPrivateFileAcl(string path)
{
    try
    {
        var identity = Environment.UserDomainName + "\\" + Environment.UserName;
        var start = new ProcessStartInfo("icacls.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(path);
        start.ArgumentList.Add("/inheritance:r");
        start.ArgumentList.Add("/grant:r");
        start.ArgumentList.Add(identity + ":(F)");
        using var process = Process.Start(start);
        if (process is null)
        {
            Console.Error.WriteLine("Peringatan: icacls.exe tidak dapat dijalankan; ACL kunci privat tidak dibatasi.");
            return;
        }
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            Console.Error.WriteLine("Peringatan: icacls.exe timeout; ACL kunci privat tidak dibatasi.");
            return;
        }
        if (process.ExitCode != 0)
        {
            var detail = (stderr + " " + stdout).Trim();
            Console.Error.WriteLine("Peringatan: ACL kunci privat tidak dapat dibatasi (exit " + process.ExitCode + "): " + detail);
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Peringatan: ACL kunci privat tidak dapat dibatasi: " + ex.Message);
    }
}

static bool IsInsideGitWorkTree(string path)
{
    var current = Path.GetFullPath(path);
    if (File.Exists(current)) current = Path.GetDirectoryName(current) ?? current;
    while (!string.IsNullOrEmpty(current))
    {
        if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git")))
            return true;
        var parent = Directory.GetParent(current)?.FullName;
        if (parent is null || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
        current = parent;
    }
    return false;
}

static Dictionary<string, string> ParseArgs(string[] args)
{
    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 1; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--")) continue;
        var key = args[i].TrimStart('-');
        var value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
        map[key] = value;
    }
    return map;
}

static string Base64UrlEncode(byte[] data)
    => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

static byte[] Base64UrlDecode(string input)
{
    var s = input.Replace('-', '+').Replace('_', '/');
    switch (s.Length % 4)
    {
        case 2: s += "=="; break;
        case 3: s += "="; break;
    }
    return Convert.FromBase64String(s);
}
