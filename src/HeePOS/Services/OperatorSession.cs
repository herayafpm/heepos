using System.Security.Cryptography;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed record OperatorAccount(long Id, string Username, string Name, string Role, bool Active)
{
    public string Label => $"{Username} · {Name} · {Role}{(Active ? "" : " · nonaktif")}";
}

/// <summary>
/// Sesi operator aktif dan aturan otorisasinya. Instalasi baru tanpa akun operator
/// berjalan dalam mode pemilik lokal (fail-open); begitu ada minimal satu akun,
/// semua pemeriksaan hak akses mewajibkan sesi aktif yang cocok.
/// </summary>
public static class OperatorSession
{
    private const string ManagerRoles = "role IN ('Pemilik','Admin')";

    public static OperatorAccount? Current { get; private set; }

    /// <summary>True bila sudah ada minimal satu akun operator di database.</summary>
    public static bool Configured
    {
        get
        {
            using var connection = Db.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM operators";
            return Convert.ToInt64(command.ExecuteScalar()) > 0;
        }
    }

    public static bool IsOwner => HasRole("role='Pemilik'");

    /// <summary>Pemilik atau Admin: mengelola barang, stok, pembelian, member, laporan, dan persetujuan.</summary>
    public static bool IsManager => HasRole(ManagerRoles);

    private static bool HasRole(string condition)
    {
        // Fail-open hanya saat belum ada akun sama sekali. Setelah akun dibuat,
        // sesi yang belum masuk (Current null) tidak memiliki hak apa pun.
        if (Current is null) return !Configured;

        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND " + condition;
        command.AddParam("$id", Current.Id);
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    public static List<OperatorAccount> Accounts()
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,username,name,role,active FROM operators ORDER BY username";
        using var reader = command.ExecuteReader();
        var result = new List<OperatorAccount>();
        while (reader.Read())
        {
            result.Add(new OperatorAccount(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4) != 0));
        }
        return result;
    }

    public static void RequireOwner()
    {
        if (!IsOwner) throw new InvalidOperationException("Masuk sebagai pemilik untuk tindakan ini.");
    }

    public static void RequireManager()
    {
        if (!IsManager) throw new InvalidOperationException("Masuk sebagai pemilik atau admin untuk tindakan ini.");
    }

    internal static void ValidateOwner(Microsoft.Data.Sqlite.SqliteConnection connection, Microsoft.Data.Sqlite.SqliteTransaction transaction)
        => ValidateRole(connection, transaction, "role='Pemilik'", "Sesi pemilik tidak berlaku. Masuk kembali.");

    internal static void ValidateManager(Microsoft.Data.Sqlite.SqliteConnection connection, Microsoft.Data.Sqlite.SqliteTransaction transaction)
        => ValidateRole(connection, transaction, ManagerRoles, "Sesi pemilik atau admin tidak berlaku. Masuk kembali.");

    private static void ValidateRole(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        string condition,
        string error)
    {
        Validate(connection, transaction);

        // Instalasi tanpa akun tetap boleh bertindak sebagai pemilik lokal.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM operators";
        if (Convert.ToInt64(command.ExecuteScalar()) == 0) return;

        command.CommandText = "SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND " + condition;
        command.AddParam("$id", Current?.Id ?? 0);
        if (Convert.ToInt64(command.ExecuteScalar()) != 1)
            throw new InvalidOperationException(error);
    }

    /// <summary>
    /// Pastikan sesi masih aktif dan perannya sama dengan yang tercatat di database.
    /// Database tanpa akun operator diterima agar instalasi baru tetap dapat digunakan.
    /// </summary>
    public static void Validate(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM operators";
        if (Convert.ToInt64(command.ExecuteScalar()) == 0) return;

        command.CommandText = "SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND role=$role";
        command.AddParam("$id", Current?.Id ?? 0);
        command.AddParam("$role", Current?.Role ?? "");
        if (Convert.ToInt64(command.ExecuteScalar()) != 1)
            throw new InvalidOperationException("Sesi operator tidak berlaku. Masuk kembali.");
    }

    public static void Save(OperatorAccount account, string password)
    {
        RequireManager();
        if (string.IsNullOrWhiteSpace(account.Username) ||
            string.IsNullOrWhiteSpace(account.Name) ||
            account.Username.Length > 50 ||
            account.Name.Length > 100 ||
            account.Role is not ("Pemilik" or "Admin" or "Kasir"))
        {
            throw new InvalidOperationException("Isi username, nama dan peran yang valid.");
        }
        if (account.Id == 0 && !Configured && account.Role != "Pemilik")
            throw new InvalidOperationException("Akun pertama harus pemilik.");
        if ((account.Id == 0 || password.Length > 0) && password.Length < 8)
            throw new InvalidOperationException("Kata sandi minimal 8 karakter.");

        using var connection = Db.Open();
        using var transaction = connection.BeginTransaction();
        var storedRole = "";
        if (account.Id > 0)
        {
            using var find = connection.CreateCommand();
            find.Transaction = transaction;
            find.CommandText = "SELECT role FROM operators WHERE id=$id";
            find.AddParam("$id", account.Id);
            storedRole = find.ExecuteScalar()?.ToString()
                ?? throw new InvalidOperationException("Akun tidak ditemukan.");
        }
        if (!IsOwner && (account.Role != "Kasir" || storedRole is not ("" or "Kasir")))
            throw new InvalidOperationException("Admin hanya dapat mengelola akun Kasir.");
        if (storedRole == "Pemilik" && (!account.Active || account.Role != "Pemilik"))
            throw new InvalidOperationException("Akun pemilik tidak dapat dinonaktifkan atau diubah perannya.");
        if (account.Role == "Pemilik")
        {
            using var check = connection.CreateCommand();
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM operators WHERE role='Pemilik' AND id<>$id";
            check.AddParam("$id", account.Id);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                throw new InvalidOperationException("Akun pemilik hanya boleh satu. Gunakan peran Admin.");
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = account.Id == 0
            ? "INSERT INTO operators(username,name,role,password,active) VALUES($u,$n,$r,$p,$a)"
            : "UPDATE operators SET username=$u,name=$n,role=$r,password=CASE WHEN $p='' THEN password ELSE $p END,active=$a WHERE id=$id";
        var hash = "";
        if (password.Length > 0)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            hash = Convert.ToBase64String(salt) + ":" +
                Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 210000, HashAlgorithmName.SHA256, 32));
        }
        command.AddParam("$u", account.Username.Trim());
        command.AddParam("$n", account.Name.Trim());
        command.AddParam("$r", account.Role);
        command.AddParam("$p", hash);
        command.AddParam("$a", account.Active ? 1 : 0);
        command.AddParam("$id", account.Id);
        command.ExecuteNonQuery();
        AuditLog.Write(connection, transaction, "operator.save", account.Username.Trim() + " · " + account.Role);
        transaction.Commit();
    }

    public static bool Login(string username, string password) => Authenticate(username, password, false);

    public static bool Approve(string username, string password) => Authenticate(username, password, true);

    private static bool Authenticate(string username, string password, bool approval)
    {
        using var connection = Db.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id,name,role,password,failures,locked_until FROM operators WHERE username=$u AND active=1";
        command.AddParam("$u", username.Trim());

        long id;
        string name;
        string role;
        string hash;
        string locked;
        int failures;
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                AuditLog.Write(connection, transaction, "operator.failed", username.Trim());
                transaction.Commit();
                return false;
            }
            id = reader.GetInt64(0);
            name = reader.GetString(1);
            role = reader.GetString(2);
            hash = reader.GetString(3);
            failures = reader.GetInt32(4);
            locked = reader.GetString(5);
        }

        if (DateTimeOffset.TryParse(locked, out var until) && until > DateTimeOffset.UtcNow)
        {
            AuditLog.Write(connection, transaction, "operator.failed", username.Trim() + " (akun terkunci)");
            transaction.Commit();
            throw new InvalidOperationException("Akun dikunci sementara. Coba kembali setelah dua menit.");
        }

        var parts = hash.Split(':');
        var salt = Convert.FromBase64String(parts[0]);
        var valid = CryptographicOperations.FixedTimeEquals(
            Convert.FromBase64String(parts[1]),
            Rfc2898DeriveBytes.Pbkdf2(password, salt, 210000, HashAlgorithmName.SHA256, 32));
        valid = valid && (!approval || role is "Pemilik" or "Admin");

        failures = valid ? 0 : failures + 1;
        command.CommandText = "UPDATE operators SET failures=$f,locked_until=$l WHERE id=$id";
        command.AddParam("$f", failures >= 5 ? 0 : failures);
        command.AddParam("$l", !valid && failures >= 5
            ? DateTime.UtcNow.AddMinutes(2).ToString("O")
            : "");
        command.AddParam("$id", id);
        command.ExecuteNonQuery();

        AuditLog.Write(
            connection,
            transaction,
            valid ? (approval ? "operator.approval" : "operator.login") : "operator.failed",
            username.Trim());
        transaction.Commit();

        if (valid && !approval)
            Current = new OperatorAccount(id, username.Trim(), name, role, true);
        return valid;
    }

    public static string? ApprovalAction { get; private set; }
    public static string? Approver { get; private set; }

    internal static IDisposable BeginApproval(string action, string approver)
    {
        ApprovalAction = action;
        Approver = approver;
        return new ApprovalScope();
    }

    internal static bool HasApproval(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        string action)
    {
        if (ApprovalAction != action || Approver is null) return false;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM operators WHERE username=$u AND active=1 AND " + ManagerRoles;
        command.AddParam("$u", Approver);
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    private sealed class ApprovalScope : IDisposable
    {
        public void Dispose()
        {
            ApprovalAction = null;
            Approver = null;
        }
    }

    /// <summary>
    /// Muat ulang akun yang sedang masuk. False bila sesi tidak berlaku lagi
    /// (belum masuk, akun dinonaktifkan, atau perannya diubah).
    /// </summary>
    internal static bool RefreshCurrent()
    {
        var account = Accounts().FirstOrDefault(a => a.Id == Current?.Id);
        if (account is null || !account.Active || account.Role != Current!.Role) return false;
        Current = account;
        return true;
    }

    /// <summary>Keluar dari sesi operator aktif (mis. ganti operator) dan catat audit.</summary>
    public static void Logout() => EndSession("operator.logout");

    /// <summary>Kunci sesi operator aktif karena idle dan catat audit terpisah.</summary>
    public static void LockForIdle() => EndSession("operator.idle.lock");

    private static void EndSession(string action)
    {
        var current = Current;
        try
        {
            if (current is not null)
            {
                using var connection = Db.Open();
                using var transaction = connection.BeginTransaction();
                AuditLog.Write(connection, transaction, action, current.Username);
                transaction.Commit();
            }
        }
        catch (Exception ex)
        {
            // Kegagalan audit tidak boleh membuat sesi tetap terbuka.
            AppLog.Warning("auth", "Audit sesi operator gagal dicatat: " + ex.Message);
        }
        finally
        {
            Current = null;
            ApprovalAction = null;
            Approver = null;
        }
    }
}
