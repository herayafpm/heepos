using System.IO;

namespace HeePOS.Infrastructure;

public static partial class AppInfo
{
    // Version dihasilkan saat build dari HeePosVersion di Directory.Build.props (AppInfo.g.cs).
    public const string ReleaseDate = "22 Desember 2026";
    public const string ProductName = "HeePOS";

    public static string VersionLabel => $"{ProductName} {Version}";
    public static string FullVersionLabel => $"{ProductName} {Version} ({ReleaseDate})";

    public static string ChangelogPath
        => FindChangelog() ?? Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");

    public static string GetChangelog()
    {
        try
        {
            var path = FindChangelog();
            if (path is not null) return File.ReadAllText(path);

            using var stream = typeof(AppInfo).Assembly
                .GetManifestResourceStream("HeePOS.CHANGELOG.md");
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }

            return $"{ProductName} {Version}\n\nRiwayat perubahan tidak ditemukan di folder aplikasi.";
        }
        catch (Exception ex)
        {
            return $"Riwayat perubahan tidak dapat dibaca: {ex.Message}";
        }
    }

    private static string? FindChangelog()
    {
        var candidates = new[]
        {
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory(),
            Path.GetDirectoryName(Environment.ProcessPath) ?? ""
        };

        foreach (var folder in candidates)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            var path = Path.Combine(folder, "CHANGELOG.md");
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
