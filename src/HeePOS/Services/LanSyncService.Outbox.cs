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
    private string MemberCode(long? memberId)
    {
        if (!memberId.HasValue) return "";
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT code FROM members WHERE id=$id";
        cmd.AddParam("$id", memberId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static string OutletCode(long? outletId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = outletId.HasValue
            ? "SELECT code FROM outlets WHERE id=$id"
            : "SELECT code FROM outlets WHERE is_default=1 LIMIT 1";
        if (outletId.HasValue) cmd.AddParam("$id", outletId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static string ShiftSyncUuid(long? shiftId)
    {
        if (!shiftId.HasValue) return "";
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sync_uuid FROM cash_shifts WHERE id=$id";
        cmd.AddParam("$id", shiftId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static LanShiftDto? LoadShiftDto(long shiftId)
    {
        using var conn = Db.Open();
        var dto = new LanShiftDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_uuid,opened_at,opened_by,opening_cash,closed_at,closed_by,closing_cash,expected_cash,
                       difference,note,status,handover_from,handover_to,handover_at,handover_note
                FROM cash_shifts WHERE id=$id
                """;
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto.SyncUuid = r.GetString(0);
            dto.OpenedAt = Db.ParseDate(r.GetString(1));
            dto.OpenedBy = r.GetString(2);
            dto.OpeningCash = r.GetInt64(3);
            dto.ClosedAt = r.IsDBNull(4) ? null : Db.ParseDate(r.GetString(4));
            dto.ClosedBy = r.GetString(5);
            dto.ClosingCash = r.IsDBNull(6) ? null : r.GetInt64(6);
            dto.ExpectedCash = r.IsDBNull(7) ? null : r.GetInt64(7);
            dto.Difference = r.IsDBNull(8) ? null : r.GetInt64(8);
            dto.Note = r.GetString(9);
            dto.Status = r.GetString(10);
            dto.HandoverFrom = r.GetString(11);
            dto.HandoverTo = r.GetString(12);
            dto.HandoverAt = r.IsDBNull(13) ? null : Db.ParseDate(r.GetString(13));
            dto.HandoverNote = r.GetString(14);
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT type,amount,note,created_at FROM cash_movements WHERE shift_id=$id ORDER BY id";
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Movements.Add(new LanShiftMovementDto
                {
                    Type = r.GetString(0), Amount = r.GetInt64(1), Note = r.GetString(2),
                    CreatedAt = Db.ParseDate(r.GetString(3))
                });
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT kind,denominations_json,total,expected,difference,blind,counted_by,created_at FROM cash_counts WHERE shift_id=$id ORDER BY id";
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Counts.Add(new LanShiftCountDto
                {
                    Kind = r.GetString(0), DenominationsJson = r.GetString(1), Total = r.GetInt64(2),
                    Expected = r.IsDBNull(3) ? null : r.GetInt64(3), Difference = r.IsDBNull(4) ? null : r.GetInt64(4),
                    Blind = r.GetInt64(5) != 0, CountedBy = r.GetString(6), CreatedAt = Db.ParseDate(r.GetString(7))
                });
        }
        return string.IsNullOrWhiteSpace(dto.SyncUuid) ? null : dto;
    }

    private static LanProductDto? LoadProductDto(long productId)
    {
        using var conn = Db.Open();
        LanProductDto? dto = null;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,category,unit,COALESCE(scale_plu,''),cost_price,sell_price,stock,min_stock,
                       track_expiry,is_active,is_favorite,is_stockless,updated_at,sync_uuid
                FROM products WHERE id=$id
                """;
            cmd.AddParam("$id", productId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto = new LanProductDto
            {
                Barcode = r.GetString(0), Name = r.GetString(1), Category = r.GetString(2), Unit = r.GetString(3),
                ScalePlu = r.GetString(4), CostPrice = r.GetInt64(5), SellPrice = r.GetInt64(6),
                Stock = r.GetInt64(7), MinStock = r.GetInt64(8), TrackExpiry = r.GetInt64(9) != 0,
                IsActive = r.GetInt64(10) != 0, IsFavorite = r.GetInt64(11) != 0, IsStockless = r.GetInt64(12) != 0,
                UpdatedAt = r.GetString(13), SyncUuid = r.GetString(14)
            };
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name,barcode,factor,sell_price,is_active FROM product_units WHERE product_id=$id";
            cmd.AddParam("$id", productId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Units.Add(new LanUnitDto
                {
                    Name = r.GetString(0), Barcode = r.GetString(1), Factor = r.GetInt64(2),
                    SellPrice = r.GetInt64(3), IsActive = r.GetInt64(4) != 0
                });
        }
        return dto;
    }

    private static LanTransferDto? LoadTransferDto(long transferId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.sync_uuid,t.number,p.barcode,lf.code,lt.code,t.qty,t.unit_cost,t.note,t.operator_name,t.created_at
            FROM stock_transfers t
            JOIN products p ON p.id=t.product_id
            JOIN stock_locations lf ON lf.id=t.from_location_id
            JOIN stock_locations lt ON lt.id=t.to_location_id
            WHERE t.id=$id
            """;
        cmd.AddParam("$id", transferId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanTransferDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), ProductBarcode = r.GetString(2),
            FromLocationCode = r.GetString(3), ToLocationCode = r.GetString(4), Qty = r.GetInt64(5),
            UnitCost = r.GetInt64(6), Note = r.GetString(7), OperatorName = r.GetString(8),
            CreatedAt = Db.ParseDate(r.GetString(9))
        };
    }

    private static LanMemberDto? LoadMemberDto(long memberId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.code,m.name,m.phone,m.email,m.address,m.note,m.points,m.total_spend,m.credit_limit,m.is_active,
                   m.updated_at,m.sync_uuid,
                   COALESCE((SELECT SUM(c.amount) FROM member_credit_entries c WHERE c.member_id=m.id),0)
            FROM members m WHERE m.id=$id
            """;
        cmd.AddParam("$id", memberId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanMemberDto
        {
            Code = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2), Email = r.GetString(3),
            Address = r.GetString(4), Note = r.GetString(5), Points = r.GetInt64(6), TotalSpend = r.GetInt64(7),
            CreditLimit = r.GetInt64(8), IsActive = r.GetInt64(9) != 0, UpdatedAt = r.GetString(10),
            SyncUuid = r.GetString(11), CreditBalance = r.GetInt64(12)
        };
    }

    private static LanVoucherDto? LoadVoucherDto(long voucherId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,updated_at,sync_uuid
            FROM vouchers WHERE id=$id
            """;
        cmd.AddParam("$id", voucherId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanVoucherDto
        {
            Code = r.GetString(0), Name = r.GetString(1), Kind = r.GetString(2), Value = r.GetInt64(3),
            MinPurchase = r.GetInt64(4), MaxDiscount = r.GetInt64(5), StartsAt = r.GetString(6), EndsAt = r.GetString(7),
            Active = r.GetInt64(8) != 0, UsageLimit = r.GetInt64(9), UsedCount = r.GetInt64(10),
            MemberOnly = r.GetInt64(11) != 0, UpdatedAt = r.GetString(12), SyncUuid = r.GetString(13)
        };
    }

    private static LanGiftCardDto? LoadGiftCardDto(long giftCardId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT code,balance,initial_balance,active,expires_at,updated_at,sync_uuid FROM gift_cards WHERE id=$id";
        cmd.AddParam("$id", giftCardId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanGiftCardDto
        {
            Code = r.GetString(0), Balance = r.GetInt64(1), InitialBalance = r.GetInt64(2),
            Active = r.GetInt64(3) != 0, ExpiresAt = r.IsDBNull(4) ? null : r.GetString(4),
            UpdatedAt = r.GetString(5), SyncUuid = r.GetString(6)
        };
    }

    private static LanPurchaseOrderDto? LoadPurchaseOrderDto(long poId)
    {
        using var conn = Db.Open();
        var dto = new LanPurchaseOrderDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT po.sync_uuid,po.number,s.name,COALESCE(s.phone,''),COALESCE(s.address,''),po.status,po.order_date,
                       po.expected_date,po.received_at,po.note,po.total,COALESCE(o.code,'')
                FROM purchase_orders po
                JOIN suppliers s ON s.id=po.supplier_id
                LEFT JOIN outlets o ON o.id=po.outlet_id
                WHERE po.id=$id
                """;
            cmd.AddParam("$id", poId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto.SyncUuid = r.GetString(0);
            dto.Number = r.GetString(1);
            dto.SupplierName = r.GetString(2);
            dto.SupplierPhone = r.GetString(3);
            dto.SupplierAddress = r.GetString(4);
            dto.Status = r.GetString(5);
            dto.OrderDate = Db.ParseDate(r.GetString(6));
            dto.ExpectedDate = r.IsDBNull(7) ? null : Db.ParseDate(r.GetString(7));
            dto.ReceivedAt = r.IsDBNull(8) ? null : Db.ParseDate(r.GetString(8));
            dto.Note = r.GetString(9);
            dto.Total = r.GetInt64(10);
            dto.OutletCode = r.GetString(11);
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,qty,unit_cost,received_qty,line_total,unit_name,unit_factor
                FROM purchase_order_items WHERE purchase_order_id=$id ORDER BY id
                """;
            cmd.AddParam("$id", poId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Items.Add(new LanPurchaseOrderItemDto
                {
                    Barcode = r.GetString(0), Name = r.GetString(1), Qty = r.GetInt64(2),
                    UnitCost = r.GetInt64(3), ReceivedQty = r.GetInt64(4), LineTotal = r.GetInt64(5),
                    UnitName = r.GetString(6), UnitFactor = r.GetInt64(7)
                });
        }
        return string.IsNullOrWhiteSpace(dto.SyncUuid) ? null : dto;
    }

    private static LanSupplierInvoiceDto? LoadSupplierInvoiceDto(long invoiceId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT i.sync_uuid,i.number,s.name,COALESCE(s.phone,''),COALESCE(s.address,''),COALESCE(po.number,''),
                   i.supplier_reference,i.invoice_date,i.due_date,i.total,i.note,COALESCE(o.code,'')
            FROM supplier_invoices i
            JOIN suppliers s ON s.id=i.supplier_id
            LEFT JOIN purchase_orders po ON po.id=i.purchase_order_id
            LEFT JOIN outlets o ON o.id=(SELECT outlet_id FROM purchase_orders WHERE id=i.purchase_order_id)
            WHERE i.id=$id
            """;
        cmd.AddParam("$id", invoiceId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierInvoiceDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), SupplierName = r.GetString(2),
            SupplierPhone = r.GetString(3), SupplierAddress = r.GetString(4), PurchaseOrderNumber = r.GetString(5),
            SupplierReference = r.GetString(6), InvoiceDate = Db.ParseDate(r.GetString(7)),
            DueDate = Db.ParseDate(r.GetString(8)), Total = r.GetInt64(9), Note = r.GetString(10),
            OutletCode = r.GetString(11)
        };
    }

    private static LanSupplierPaymentDto? LoadSupplierPaymentDto(long paymentId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.sync_uuid,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),p.amount,p.method,p.reference,p.created_at
            FROM supplier_payments p LEFT JOIN supplier_invoices i ON i.id=p.invoice_id
            WHERE p.id=$id
            """;
        cmd.AddParam("$id", paymentId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierPaymentDto
        {
            SyncUuid = r.GetString(0), InvoiceSyncUuid = r.GetString(1), InvoiceNumber = r.GetString(2),
            Amount = r.GetInt64(3), Method = r.GetString(4), Reference = r.GetString(5),
            CreatedAt = Db.ParseDate(r.GetString(6))
        };
    }

    private static LanSupplierReturnDto? LoadSupplierReturnDto(long returnId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.sync_uuid,r.number,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),r.total,r.refund_amount,
                   r.refund_method,r.note,r.created_at
            FROM supplier_returns r LEFT JOIN supplier_invoices i ON i.id=r.invoice_id
            WHERE r.id=$id
            """;
        cmd.AddParam("$id", returnId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierReturnDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), InvoiceSyncUuid = r.GetString(2),
            InvoiceNumber = r.GetString(3), Total = r.GetInt64(4), RefundAmount = r.GetInt64(5),
            RefundMethod = r.GetString(6), Note = r.GetString(7), CreatedAt = Db.ParseDate(r.GetString(8))
        };
    }

    private static LanSupplierRefundDto? LoadSupplierRefundDto(long refundId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.sync_uuid,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),r.amount,r.method,r.reference,r.created_at
            FROM supplier_refund_receipts r LEFT JOIN supplier_invoices i ON i.id=r.invoice_id
            WHERE r.id=$id
            """;
        cmd.AddParam("$id", refundId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierRefundDto
        {
            SyncUuid = r.GetString(0), InvoiceSyncUuid = r.GetString(1), InvoiceNumber = r.GetString(2),
            Amount = r.GetInt64(3), Method = r.GetString(4), Reference = r.GetString(5),
            CreatedAt = Db.ParseDate(r.GetString(6))
        };
    }
}
