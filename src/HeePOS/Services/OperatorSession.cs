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
    public static bool IsOwner {
        get {
            if(Current is null) return !Configured;
            using var c=Db.Open(); using var q=c.CreateCommand();
            q.CommandText="SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND role='Pemilik'"; q.AddParam("$id",Current.Id);
            return Convert.ToInt64(q.ExecuteScalar())==1;
        }
    }
    public static List<OperatorAccount> Accounts()
    {
        using var c=Db.Open(); using var q=c.CreateCommand(); q.CommandText="SELECT id,username,name,role,active FROM operators ORDER BY username";
        using var r=q.ExecuteReader(); var result=new List<OperatorAccount>();
        while(r.Read()) result.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4)!=0)); return result;
    }
    public static void RequireOwner() { if(!IsOwner) throw new InvalidOperationException("Masuk sebagai pemilik untuk tindakan ini."); }
    internal static void ValidateOwner(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        Validate(c, tx);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT COUNT(*) FROM operators";
        if (Convert.ToInt64(q.ExecuteScalar()) == 0) return;
        q.CommandText = "SELECT COUNT(*) FROM operators WHERE id=$id AND active=1 AND role='Pemilik'";
        q.AddParam("$id", Current?.Id ?? 0);
        if (Convert.ToInt64(q.ExecuteScalar()) != 1)
            throw new InvalidOperationException("Sesi pemilik tidak berlaku. Masuk kembali.");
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
        RequireOwner();
        if(string.IsNullOrWhiteSpace(account.Username)||string.IsNullOrWhiteSpace(account.Name)||account.Username.Length>50||account.Name.Length>100||account.Role is not ("Pemilik" or "Kasir")) throw new InvalidOperationException("Isi username, nama dan peran yang valid.");
        if(account.Id==0 && !Configured && account.Role!="Pemilik") throw new InvalidOperationException("Akun pertama harus pemilik.");
        if((account.Id==0 || password.Length>0)&&password.Length<8) throw new InvalidOperationException("Kata sandi minimal 8 karakter.");
        using var c=Db.Open(); using var tx=c.BeginTransaction();
        if(account.Id>0 && (!account.Active||account.Role!="Pemilik")) {
            using var check=c.CreateCommand(); check.Transaction=tx; check.CommandText="SELECT COUNT(*) FROM operators WHERE active=1 AND role='Pemilik' AND id<>$id"; check.AddParam("$id",account.Id);
            if(Convert.ToInt64(check.ExecuteScalar())==0) throw new InvalidOperationException("Sisakan minimal satu pemilik aktif.");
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
        valid = valid && (!approval || role=="Pemilik");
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
        q.CommandText="SELECT COUNT(*) FROM operators WHERE username=$u AND active=1 AND role='Pemilik'";
        q.AddParam("$u",Approver);return Convert.ToInt64(q.ExecuteScalar())==1;
    }
    private sealed class ApprovalScope : IDisposable
    {
        public void Dispose() { ApprovalAction=null; Approver=null; }
    }
    public static void Logout() { Current=null; ApprovalAction=null; Approver=null; }
}
