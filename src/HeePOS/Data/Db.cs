using System.Diagnostics;
using System.IO;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed record DatabaseCheckResult(bool Ok, string Message, long ElapsedMs);

public static class AppPaths
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string DefaultDataDirectory => Path.Combine(LocalAppData, "HeePOS");
    public static string LegacyDataDirectory => Path.Combine(LocalAppData, "MinimarketPos");
    public static string DataDirectory { get; } = ResolveDataDirectory();

    private static string ResolveDataDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("HEEPOS_DATA");
        if (string.IsNullOrWhiteSpace(overridePath))
            overridePath = Environment.GetEnvironmentVariable("MINIMARKETPOS_DATA");
        return string.IsNullOrWhiteSpace(overridePath) ? DefaultDataDirectory : overridePath;
    }

    public static string DatabasePath => Path.Combine(DataDirectory, "pos.db");
    public static string DefaultBackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Backup HeePOS");

    public static string SupportKeyFolder => Path.Combine(DataDirectory, "Support");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        MigrateLegacyDataIfNeeded();
    }

    /// <summary>Pindahkan data dari folder aplikasi lama (MinimarketPos) ke HeePOS.</summary>
    private static void MigrateLegacyDataIfNeeded()
    {
        if (!string.Equals(DataDirectory, DefaultDataDirectory, StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(DatabasePath)) return;

        var legacyDb = Path.Combine(LegacyDataDirectory, "pos.db");
        if (!File.Exists(legacyDb)) return;

        try
        {
            foreach (var name in new[] { "pos.db", "pos.db-wal", "pos.db-shm", "restore-info.txt" })
            {
                var source = Path.Combine(LegacyDataDirectory, name);
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(DataDirectory, name), true);
            }

            var legacySupport = Path.Combine(LegacyDataDirectory, "Support");
            if (Directory.Exists(legacySupport))
            {
                var targetSupport = Path.Combine(DataDirectory, "Support");
                Directory.CreateDirectory(targetSupport);
                foreach (var file in Directory.GetFiles(legacySupport))
                    File.Copy(file, Path.Combine(targetSupport, Path.GetFileName(file)), true);
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Data lama ditemukan di " + LegacyDataDirectory +
                ", tetapi gagal dipindahkan ke " + DataDirectory +
                ". Tutup aplikasi lain, pastikan file tidak terkunci, lalu coba lagi. Detail: " + ex.Message, ex);
        }
    }
}

public static partial class Db
{
    private static string _connectionString = "";
    private static string? _databaseKeySql;
    private static readonly AsyncLocal<string?> _outletDatabasePath = new();

    private sealed class DatabaseScope : IDisposable
    {
        private readonly string? _previous;
        private bool _disposed;
        public DatabaseScope(string? path) { _previous = _outletDatabasePath.Value; _outletDatabasePath.Value = path; }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _outletDatabasePath.Value = _previous;
        }
    }

    /// <summary>Mengarahkan Db.Open() pada thread/async ini ke database outlet tertentu (host multi-outlet).</summary>
    public static IDisposable UseOutletDatabase(string? path) => new DatabaseScope(path);

    public static string? CurrentDatabasePath => _outletDatabasePath.Value ?? AppPaths.DatabasePath;

    public const int CurrentSchemaVersion = 22;

    public static string? DatabaseKeySql => _databaseKeySql;

    // Production keeps FULL durability. Test harnesses may opt into NORMAL to
    // avoid an fsync per transaction while exercising the same code paths.
    private static readonly string SynchronousMode =
        string.Equals(Environment.GetEnvironmentVariable("HEEPOS_SQLITE_SYNCHRONOUS"),
            "NORMAL", StringComparison.OrdinalIgnoreCase) ? "NORMAL" : "FULL";

    public static string BuildConnectionString(string path, bool foreignKeys = true)
        => new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = foreignKeys,
            DefaultTimeout = 30,
            Pooling = false
        }.ToString();

    public static void ApplyKey(SqliteConnection connection, string? keySql)
    {
        if (string.IsNullOrWhiteSpace(keySql)) return;
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA key = \"{keySql}\"";
        cmd.ExecuteNonQuery();
    }

    public static SqliteConnection OpenKeyed(string path, string keySql, bool create = true, bool readWrite = true)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            DefaultTimeout = 30,
            Pooling = false,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : readWrite ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly
        }.ToString());
        try
        {
            connection.Open();
            ApplyKey(connection, keySql);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
            cmd.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public static bool IsPlaintextSqliteFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 16) return false;
            Span<byte> header = stackalloc byte[16];
            stream.ReadExactly(header);
            return System.Text.Encoding.ASCII.GetString(header[..15]) == "SQLite format 3";
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static SqliteConnection Open()
    {
        if (DatabaseAccess.RestartRequired)
            throw new InvalidOperationException("Data telah dipulihkan. Tutup dan buka kembali aplikasi.");
        var access = DatabaseAccess.Acquire(exclusive: false);
        var scopedPath = _outletDatabasePath.Value;
        if (scopedPath is not null)
        {
            var scopedConnection = new SqliteConnection(BuildConnectionString(scopedPath));
            scopedConnection.StateChange += (_, e) => { if (e.CurrentState == System.Data.ConnectionState.Closed) access.Dispose(); };
            try
            {
                scopedConnection.Open();
                ApplyKey(scopedConnection, _databaseKeySql);
                using var scopedCmd = scopedConnection.CreateCommand();
                scopedCmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
                scopedCmd.ExecuteNonQuery();
                return scopedConnection;
            }
            catch { scopedConnection.Dispose(); access.Dispose(); throw; }
        }
        if (string.IsNullOrEmpty(_connectionString))
            _connectionString = BuildConnectionString(AppPaths.DatabasePath);

        var conn = new SqliteConnection(_connectionString);
        conn.StateChange += (_, e) => { if (e.CurrentState == System.Data.ConnectionState.Closed) access.Dispose(); };
        try
        {
            conn.Open();
            ApplyKey(conn, _databaseKeySql);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
            cmd.ExecuteNonQuery();
            return conn;
        }
        catch { conn.Dispose(); access.Dispose(); throw; }
    }

    public static void AddParam(this SqliteCommand cmd, string name, object? value)
        => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    public static string Iso(DateTime value)
        => value.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime ParseDate(string value)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var styles = System.Globalization.DateTimeStyles.None;
        string[] formats =
        {
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd HH.mm.ss",
            "yyyy-MM-dd HH:mm",
            "yyyy-MM-dd HH.mm",
            "yyyy-MM-dd"
        };

        if (DateTime.TryParseExact(value, formats, invariant, styles, out var exact)) return exact;
        if (DateTime.TryParse(value, invariant, styles, out exact)) return exact;
        return DateTime.TryParse(value, out exact) ? exact : DateTime.MinValue;
    }
}
