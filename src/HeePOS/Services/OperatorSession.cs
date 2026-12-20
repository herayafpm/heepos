using System.Security.Cryptography;
using HeePOS.Data;

namespace HeePOS.Services;

public sealed record OperatorAccount(long Id, string Username, string Name, string Role, bool Active)
{
    public string Label => $"{Username} · {Name} · {Role}{(Active ? "" : " · nonaktif")}";
}

public static class OperatorSession
{
    public static OperatorAccount? Current { get; private set; }
    public static bool Configured { get { using var c=Db.Open(); using var q=c.CreateCommand(); q.CommandText="SELECT COUNT(*) FROM operators"; return Convert.ToInt64(q.ExecuteScalar())>0; } }
    public static bool IsOwner => HasRole("role='Pemilik'");
    /// <summary>Pemilik atau Admin: mengelola barang, stok, pembelian, member, laporan, dan persetujuan.</summary>
    public static bool IsManager => HasRole(ManagerRoles);
    private const string ManagerRoles = "role IN ('Pemilik','Admin')";
    private static bool HasRole(string condition) {
            if(Current is null) return !Configured;
            using var c=Db.Open(); using var q=c.CreateCommand();
            q.CommandText="SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND "+condition; q.AddParam("$id",Current.Id);
            return Convert.ToInt64(q.ExecuteScalar())==1;
    }
    public static List<OperatorAccount> Accounts()
    {
        using var c=Db.Open(); using var q=c.CreateCommand(); q.CommandText="SELECT id,username,name,role,active FROM operators ORDER BY username";
        using var r=q.ExecuteReader(); var result=new List<OperatorAccount>();
        while(r.Read()) result.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4)!=0)); return result;
    }
    public static void RequireOwner() { if(!IsOwner) throw new InvalidOperationException("Masuk sebagai pemilik untuk tindakan ini."); }
    public static void RequireManager() { if(!IsManager) throw new InvalidOperationException("Masuk sebagai pemilik atau admin untuk tindakan ini."); }
    internal static void ValidateOwner(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
        => ValidateRole(c, tx, "role='Pemilik'", "Sesi pemilik tidak berlaku. Masuk kembali.");
    internal static void ValidateManager(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
        => ValidateRole(c, tx, ManagerRoles, "Sesi pemilik atau admin tidak berlaku. Masuk kembali.");
    private static void ValidateRole(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, string condition, string error)
    {
        Validate(c, tx);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT COUNT(*) FROM operators";
        if (Convert.ToInt64(q.ExecuteScalar()) == 0) return;
        q.CommandText = "SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND " + condition;
        q.AddParam("$id", Current?.Id ?? 0);
        if (Convert.ToInt64(q.ExecuteScalar()) != 1)
            throw new InvalidOperationException(error);
    }
    public static void Validate(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText="SELECT COUNT(*) FROM operators"; if(Convert.ToInt64(q.ExecuteScalar())==0) return;
        q.CommandText="SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND role=$role";
        q.AddParam("$id",Current?.Id ?? 0); q.AddParam("$role",Current?.Role ?? "");
        if(Convert.ToInt64(q.ExecuteScalar())!=1) throw new InvalidOperationException("Sesi operator tidak berlaku. Masuk kembali.");
    }
    public static void Save(OperatorAccount account, string password)
    {
        RequireManager();
        if(string.IsNullOrWhiteSpace(account.Username)||string.IsNullOrWhiteSpace(account.Name)||account.Username.Length>50||account.Name.Length>100||account.Role is not ("Pemilik" or "Admin" or "Kasir")) throw new InvalidOperationException("Isi username, nama dan peran yang valid.");
        if(account.Id==0 && !Configured && account.Role!="Pemilik") throw new InvalidOperationException("Akun pertama harus pemilik.");
        if((account.Id==0 || password.Length>0)&&password.Length<8) throw new InvalidOperationException("Kata sandi minimal 8 karakter.");
        using var c=Db.Open(); using var tx=c.BeginTransaction();
        var stored="";
        if(account.Id>0) {
            using var find=c.CreateCommand(); find.Transaction=tx; find.CommandText="SELECT role FROM operators WHERE id=$id"; find.AddParam("$id",account.Id);
            stored=find.ExecuteScalar()?.ToString() ?? throw new InvalidOperationException("Akun tidak ditemukan.");
        }
        if(!IsOwner && (account.Role!="Kasir" || stored is not ("" or "Kasir"))) throw new InvalidOperationException("Admin hanya dapat mengelola akun Kasir.");
        if(stored=="Pemilik" && (!account.Active||account.Role!="Pemilik")) throw new InvalidOperationException("Akun pemilik tidak dapat dinonaktifkan atau diubah perannya.");
        if(account.Role=="Pemilik") {
            using var check=c.CreateCommand(); check.Transaction=tx; check.CommandText="SELECT COUNT(*) FROM operators WHERE role='Pemilik' AND id<>$id"; check.AddParam("$id",account.Id);
            if(Convert.ToInt64(check.ExecuteScalar())>0) throw new InvalidOperationException("Akun pemilik hanya boleh satu. Gunakan peran Admin.");
        }
        using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText=account.Id==0 ? "INSERT INTO operators(username,name,role,password,active) VALUES($u,$n,$r,$p,$a)" : "UPDATE operators SET username=$u,name=$n,role=$r,password=CASE WHEN $p='' THEN password ELSE $p END,active=$a WHERE id=$id";
        var hash=""; if(password.Length>0) { var salt=RandomNumberGenerator.GetBytes(16); hash=Convert.ToBase64String(salt)+":"+Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,HashAlgorithmName.SHA256,32)); }
        q.AddParam("$u",account.Username.Trim()); q.AddParam("$n",account.Name.Trim()); q.AddParam("$r",account.Role); q.AddParam("$p",hash); q.AddParam("$a",account.Active?1:0); q.AddParam("$id",account.Id); q.ExecuteNonQuery();
        AuditLog.Write(c,tx,"operator.save",account.Username+" · "+account.Role); tx.Commit();
    }
    public static bool Login(string username,string password) => Authenticate(username,password,false);
    public static bool Approve(string username,string password) => Authenticate(username,password,true);
    private static bool Authenticate(string username,string password,bool approval)
    {
        using var c=Db.Open(); using var tx=c.BeginTransaction(); using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText="SELECT id,name,role,password,failures,locked_until FROM operators WHERE username=$u AND active=1"; q.AddParam("$u",username.Trim());
        long id; string name,role,hash,locked; int failures;
        using(var r=q.ExecuteReader()) { if(!r.Read()) return false; id=r.GetInt64(0); name=r.GetString(1); role=r.GetString(2); hash=r.GetString(3); failures=r.GetInt32(4); locked=r.GetString(5); }
        if(DateTimeOffset.TryParse(locked,out var until)&&until>DateTimeOffset.UtcNow) throw new InvalidOperationException("Akun dikunci sementara. Coba kembali setelah dua menit.");
        var parts=hash.Split(':'); var salt=Convert.FromBase64String(parts[0]);
        var valid=CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(parts[1]),Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,HashAlgorithmName.SHA256,32));
        valid = valid && (!approval || role is "Pemilik" or "Admin");
        failures=valid?0:failures+1; q.CommandText="UPDATE operators SET failures=$f,locked_until=$l WHERE id=$id";
        q.AddParam("$f",failures>=5?0:failures); q.AddParam("$l",!valid&&failures>=5?DateTime.UtcNow.AddMinutes(2).ToString("O"):""); q.AddParam("$id",id); q.ExecuteNonQuery();
        AuditLog.Write(c,tx,valid?(approval?"operator.approval":"operator.login"):"operator.failed",username.Trim()); tx.Commit();
        if(valid && !approval) Current=new(id,username.Trim(),name,role,true); return valid;
    }
    public static string? ApprovalAction { get; private set; }
    public static string? Approver { get; private set; }
    internal static IDisposable BeginApproval(string action,string approver)
    {
        ApprovalAction=action; Approver=approver;
        return new ApprovalScope();
    }
    internal static bool HasApproval(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, string action)
    {
        if(ApprovalAction!=action || Approver is null) return false;
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT COUNT(*) FROM operators WHERE username=$u AND active=1 AND "+ManagerRoles;
        q.AddParam("$u",Approver);return Convert.ToInt64(q.ExecuteScalar())==1;
    }
    private sealed class ApprovalScope : IDisposable
    {
        public void Dispose() { ApprovalAction=null; Approver=null; }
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
    public static void Logout() { Current=null; ApprovalAction=null; Approver=null; }
}
