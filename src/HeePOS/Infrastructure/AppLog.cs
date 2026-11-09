using System.IO;
using System.Text;
using HeePOS.Data;

namespace HeePOS.Infrastructure;

/// <summary>Log sederhana ke folder data aplikasi. Tidak boleh mengganggu operasi utama.</summary>
public static class AppLog
{
    private static readonly object Sync = new();

    public static string Folder => Path.Combine(AppPaths.DataDirectory, "Logs");

    public static string CurrentFile => Path.Combine(Folder, $"app-{DateTime.Today:yyyyMMdd}.log");

    public static void Info(string category, string message) => Write("INFO", category, message, null);

    public static void Warning(string category, string message) => Write("WARN", category, message, null);

    public static void Error(string category, string message, Exception? exception = null)
        => Write("ERROR", category, message, exception);

    private static void Write(string level, string category, string message, Exception? exception)
    {
        try
        {
            var line = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                .Append(" [").Append(level).Append("] ")
                .Append('[').Append(category).Append("] ")
                .Append(message);
            if (exception is not null)
                line.Append(Environment.NewLine).Append(exception);

            lock (Sync)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(CurrentFile, line + Environment.NewLine, Encoding.UTF8);
                TrimIfNeeded();
            }
        }
        catch
        {
            // Log tidak boleh membuat aplikasi gagal.
        }
    }

    private static void TrimIfNeeded()
    {
        try
        {
            var file = new FileInfo(CurrentFile);
            if (!file.Exists || file.Length < 2 * 1024 * 1024) return;

            var backup = CurrentFile + ".old";
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(CurrentFile, backup);
        }
        catch { /* abaikan */ }
    }
}
