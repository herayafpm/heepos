using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

internal static class AuditLog
{
    public static void Write(SqliteConnection connection, SqliteTransaction transaction, string action, string detail)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO audit_logs(action,detail,created_at) VALUES($action,$detail,$now)";
        command.AddParam("$action", action);
        command.AddParam("$detail", $"[{HeePOS.Services.OperatorSession.Current?.Name ?? "Pemilik lokal"}] {detail}{(HeePOS.Services.OperatorSession.Approver is string approver ? " · disetujui " + approver + " · " + HeePOS.Services.OperatorSession.ApprovalAction : "")}");
        command.AddParam("$now", Db.Iso(DateTime.Now));
        command.ExecuteNonQuery();
    }
}
