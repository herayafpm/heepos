using System.IO;

namespace HeePOS.Data;

public static class DatabaseAccess
{
    public static bool RestartRequired { get; private set; }

    internal static FileStream Acquire(bool exclusive)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        try
        {
            return new FileStream(Path.Combine(AppPaths.DataDirectory, "database-access.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite,
                exclusive ? FileShare.None : FileShare.ReadWrite);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(exclusive
                ? "Database sedang dipakai. Tutup operasi atau aplikasi HeePOS lain sebelum restore."
                : "Database sedang dipulihkan. Tunggu proses selesai dan buka kembali aplikasi.", ex);
        }
    }

    internal static void RequireRestart() => RestartRequired = true;
}
