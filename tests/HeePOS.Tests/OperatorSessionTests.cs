using System;
using System.Linq;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class OperatorSessionTests
{
    [Fact]
    public void Fail_open_is_limited_to_installations_without_operator_accounts()
    {
        ClearOperators();
        try
        {
            Assert.True(OperatorSession.IsOwner);
            Assert.True(OperatorSession.IsManager);
            using (var connection = Db.Open())
            using (var transaction = connection.BeginTransaction())
            {
                OperatorSession.Validate(connection, transaction);
                OperatorSession.ValidateOwner(connection, transaction);
                OperatorSession.ValidateManager(connection, transaction);
            }

            OperatorSession.Save(new OperatorAccount(0, "sess-owner", "Pemilik Sesi", "Pemilik", true), "password123");
            Assert.False(OperatorSession.IsOwner);
            Assert.False(OperatorSession.IsManager);
            using (var connection = Db.Open())
            using (var transaction = connection.BeginTransaction())
            {
                Assert.Throws<InvalidOperationException>(() =>
                    OperatorSession.Validate(connection, transaction));
                Assert.Throws<InvalidOperationException>(() =>
                    OperatorSession.ValidateOwner(connection, transaction));
                Assert.Throws<InvalidOperationException>(() =>
                    OperatorSession.ValidateManager(connection, transaction));
            }
        }
        finally
        {
            ClearOperators();
        }
    }

    [Fact]
    public void Logout_and_idle_lock_clear_session_and_write_distinct_audit_entries()
    {
        ClearOperators();
        try
        {
            OperatorSession.Save(
                new OperatorAccount(0, "sess-audit", "Pemilik Audit", "Pemilik", true), "password123");
            Assert.True(OperatorSession.Login("sess-audit", "password123"));
            Assert.NotNull(OperatorSession.Current);

            OperatorSession.Logout();
            Assert.Null(OperatorSession.Current);
            var logout = new SettingsRepository().GetAuditLogs(50).FirstOrDefault(e => e.Action == "operator.logout");
            Assert.NotNull(logout);
            Assert.Contains("sess-audit", logout!.Detail);
            Assert.Contains("Pemilik Audit", logout.Detail);
            Assert.Equal("Operator keluar", logout.ActionLabel);

            Assert.True(OperatorSession.Login("sess-audit", "password123"));
            OperatorSession.LockForIdle();
            Assert.Null(OperatorSession.Current);
            var locked = new SettingsRepository().GetAuditLogs(50).FirstOrDefault(e => e.Action == "operator.idle.lock");
            Assert.NotNull(locked);
            Assert.Contains("sess-audit", locked!.Detail);
            Assert.Equal("Sesi dikunci otomatis", locked.ActionLabel);
        }
        finally
        {
            OperatorSession.Logout();
            ClearOperators();
        }
    }

    [Fact]
    public void Audit_failure_does_not_keep_the_operator_session_open()
    {
        ClearOperators();
        try
        {
            OperatorSession.Save(
                new OperatorAccount(0, "sess-fail", "Pemilik Gagal", "Pemilik", true), "password123");
            Assert.True(OperatorSession.Login("sess-fail", "password123"));

            using (var connection = Db.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "CREATE TRIGGER IF NOT EXISTS reject_logout_audit BEFORE INSERT ON audit_logs " +
                    "WHEN NEW.action='operator.logout' BEGIN SELECT RAISE(ABORT,'injected logout audit failure'); END";
                command.ExecuteNonQuery();
            }

            OperatorSession.Logout();
            Assert.Null(OperatorSession.Current);
            Assert.False(OperatorSession.IsOwner);

            using (var connection = Db.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DROP TRIGGER IF EXISTS reject_logout_audit";
                command.ExecuteNonQuery();
            }
        }
        finally
        {
            using (var connection = Db.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DROP TRIGGER IF EXISTS reject_logout_audit";
                command.ExecuteNonQuery();
            }
            OperatorSession.Logout();
            ClearOperators();
        }
    }

    [Fact]
    public void Unknown_username_and_locked_account_login_failures_are_audited()
    {
        ClearOperators();
        try
        {
            OperatorSession.Save(new OperatorAccount(0, "sess-lock", "Pemilik Kunci", "Pemilik", true), "password123");
            OperatorSession.Logout();
            Assert.False(OperatorSession.Login("sess-tidak-ada", "salah"));
            var unknown = new SettingsRepository().GetAuditLogs(50).FirstOrDefault(e =>
                e.Action == "operator.failed" && e.Detail.Contains("sess-tidak-ada"));
            Assert.NotNull(unknown);

            for (var i = 0; i < 5; i++)
            {
                OperatorSession.Logout();
                Assert.False(OperatorSession.Login("sess-lock", "salah-" + i));
            }
            OperatorSession.Logout();
            Assert.Throws<InvalidOperationException>(() => OperatorSession.Login("sess-lock", "password123"));
            var locked = new SettingsRepository().GetAuditLogs(80).FirstOrDefault(e =>
                e.Action == "operator.failed" && e.Detail.Contains("(akun terkunci)"));
            Assert.NotNull(locked);
        }
        finally
        {
            ClearOperators();
        }
    }

    [Fact]
    public void Operator_audit_actions_have_indonesian_labels()
    {
        Assert.Equal("Operator masuk", new AuditLogEntry { Action = "operator.login" }.ActionLabel);
        Assert.Equal("Operator keluar", new AuditLogEntry { Action = "operator.logout" }.ActionLabel);
        Assert.Equal("Sesi dikunci otomatis", new AuditLogEntry { Action = "operator.idle.lock" }.ActionLabel);
        Assert.Equal("Login operator gagal", new AuditLogEntry { Action = "operator.failed" }.ActionLabel);
        Assert.Equal("Persetujuan operator", new AuditLogEntry { Action = "operator.approval" }.ActionLabel);
        Assert.Equal("Akun operator disimpan", new AuditLogEntry { Action = "operator.save" }.ActionLabel);
    }

    private static void ClearOperators()
    {
        OperatorSession.Logout();
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM operators";
        command.ExecuteNonQuery();
    }
}
