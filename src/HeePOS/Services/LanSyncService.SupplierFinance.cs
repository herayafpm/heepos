using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

public sealed partial class LanSyncService
{
    public static bool ApplyRemoteSupplierInvoice(SqliteConnection conn, SqliteTransaction tx, LanSupplierInvoiceDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Faktur pemasok sinkronisasi tanpa UUID.");
        if (string.IsNullOrWhiteSpace(dto.SupplierName)) throw new InvalidOperationException("Faktur pemasok tanpa nama pemasok.");
        var now = Db.Iso(DateTime.Now);
        long supplierId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM suppliers WHERE name=$n COLLATE NOCASE LIMIT 1";
            find.AddParam("$n", dto.SupplierName.Trim());
            if (find.ExecuteScalar() is long sid) supplierId = sid;
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO suppliers(name,phone,address,note,is_active,created_at,updated_at,sync_uuid)
                    VALUES($n,$p,$a,'Dari sinkronisasi terminal',1,$now,$now,$uuid)
                    """;
                insert.AddParam("$n", dto.SupplierName.Trim()); insert.AddParam("$p", dto.SupplierPhone ?? "");
                insert.AddParam("$a", dto.SupplierAddress ?? ""); insert.AddParam("$now", now);
                insert.AddParam("$uuid", SyncIds.NewUuid());
                insert.ExecuteNonQuery();
                using var idCmd = conn.CreateCommand();
                idCmd.Transaction = tx; idCmd.CommandText = "SELECT last_insert_rowid()";
                supplierId = Convert.ToInt64(idCmd.ExecuteScalar());
            }
        }
        long? poId = null;
        if (!string.IsNullOrWhiteSpace(dto.PurchaseOrderNumber))
        {
            using var findPo = conn.CreateCommand();
            findPo.Transaction = tx;
            findPo.CommandText = "SELECT id FROM purchase_orders WHERE number=$n LIMIT 1";
            findPo.AddParam("$n", dto.PurchaseOrderNumber.Trim());
            if (findPo.ExecuteScalar() is long pid) poId = pid;
        }
        long outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long oid) outletId = oid;
        }
        long? existing = null;
        string existingNumber = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,number FROM supplier_invoices
                WHERE sync_uuid=$u OR ($ref<>'' AND supplier_id=$s AND supplier_reference=$ref)
                ORDER BY CASE WHEN sync_uuid=$u THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$u", dto.SyncUuid); find.AddParam("$s", supplierId);
            find.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); existingNumber = r.GetString(1); }
        }
        if (existing is null)
        {
            var number = string.IsNullOrWhiteSpace(dto.Number) ? "BILL-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
            using (var check = conn.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = "SELECT COUNT(*) FROM supplier_invoices WHERE number=$n";
                check.AddParam("$n", number);
                if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
            }
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO supplier_invoices(number,supplier_id,purchase_order_id,supplier_reference,invoice_date,due_date,total,note,sync_uuid)
                VALUES($number,$supplier,$po,$ref,$date,$due,$total,$note,$uuid)
                """;
            insert.AddParam("$number", number); insert.AddParam("$supplier", supplierId);
            insert.AddParam("$po", poId); insert.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            insert.AddParam("$date", Db.Iso(dto.InvoiceDate == default ? DateTime.Today : dto.InvoiceDate.Date));
            insert.AddParam("$due", Db.Iso(dto.DueDate == default ? DateTime.Today : dto.DueDate.Date));
            insert.AddParam("$total", dto.Total); insert.AddParam("$note", dto.Note ?? "");
            insert.AddParam("$uuid", dto.SyncUuid);
            insert.ExecuteNonQuery();
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE supplier_invoices SET supplier_id=$supplier, purchase_order_id=$po, supplier_reference=$ref,
                    invoice_date=$date, due_date=$due, total=$total, note=$note, sync_uuid=CASE WHEN sync_uuid='' THEN $uuid ELSE sync_uuid END
                WHERE id=$id
                """;
            update.AddParam("$id", existing.Value); update.AddParam("$supplier", supplierId);
            update.AddParam("$po", poId); update.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            update.AddParam("$date", Db.Iso(dto.InvoiceDate == default ? DateTime.Today : dto.InvoiceDate.Date));
            update.AddParam("$due", Db.Iso(dto.DueDate == default ? DateTime.Today : dto.DueDate.Date));
            update.AddParam("$total", dto.Total); update.AddParam("$note", dto.Note ?? "");
            update.AddParam("$uuid", dto.SyncUuid);
            update.ExecuteNonQuery();
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "supplier_invoice:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "supplier_invoice", dto.SyncUuid, "upsert", new { dto.Number, dto.Total });
        return true;
    }

    public static bool ApplyRemoteSupplierPayment(SqliteConnection conn, SqliteTransaction tx, LanSupplierPaymentDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Pembayaran pemasok sinkronisasi tanpa UUID.");
        if (dto.Amount <= 0) throw new InvalidOperationException("Nominal pembayaran pemasok sinkronisasi tidak valid.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_payments WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk pembayaran tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_payments(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid)
            VALUES($id,$amount,$method,$ref,$created,NULL,$uuid)
            """;
        insert.AddParam("$id", invoiceId); insert.AddParam("$amount", dto.Amount);
        insert.AddParam("$method", dto.Method is "Tunai" or "Transfer" ? dto.Method : "Transfer");
        insert.AddParam("$ref", dto.Reference ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_payment:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_payment", dto.SyncUuid, "upsert", new { dto.InvoiceNumber, dto.Amount, dto.Method });
        return true;
    }

    public static bool ApplyRemoteSupplierReturn(SqliteConnection conn, SqliteTransaction tx, LanSupplierReturnDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Retur pemasok sinkronisasi tanpa UUID.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_returns WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk retur tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "PR-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM supplier_returns WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_returns(number,invoice_id,total,refund_amount,refund_method,note,created_at,shift_id,sync_uuid)
            VALUES($number,$invoice,$total,$refund,$method,$note,$created,NULL,$uuid)
            """;
        insert.AddParam("$number", number); insert.AddParam("$invoice", invoiceId);
        insert.AddParam("$total", dto.Total); insert.AddParam("$refund", dto.RefundAmount);
        insert.AddParam("$method", dto.RefundAmount > 0 ? dto.RefundMethod ?? "" : "");
        insert.AddParam("$note", dto.Note ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_return:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_return", dto.SyncUuid, "upsert", new { dto.Number, dto.Total, dto.RefundAmount });
        return true;
    }

    public static bool ApplyRemoteSupplierRefund(SqliteConnection conn, SqliteTransaction tx, LanSupplierRefundDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Refund pemasok sinkronisasi tanpa UUID.");
        if (dto.Amount <= 0) throw new InvalidOperationException("Nominal refund pemasok tidak valid.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_refund_receipts WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk refund tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_refund_receipts(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid)
            VALUES($id,$amount,$method,$ref,$created,NULL,$uuid)
            """;
        insert.AddParam("$id", invoiceId); insert.AddParam("$amount", dto.Amount);
        insert.AddParam("$method", dto.Method is "Tunai" or "Transfer" ? dto.Method : "Transfer");
        insert.AddParam("$ref", dto.Reference ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_refund:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_refund", dto.SyncUuid, "upsert", new { dto.InvoiceNumber, dto.Amount, dto.Method });
        return true;
    }
}
