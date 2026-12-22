using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class SaleRepository
{
    private static Sale? LoadSale(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        Sale? sale;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT * FROM sales WHERE id = $id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            sale = MapSale(reader);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT si.*, COALESCE((SELECT SUM(amount) FROM sale_return_items WHERE sale_item_id = si.id),0) AS refunded_amount FROM sale_items si WHERE sale_id = $id ORDER BY id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) sale.Items.Add(MapItem(reader));
        }
        return sale;
    }

    private static long LastId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT last_insert_rowid()";
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private static bool SaleNumberExists(SqliteConnection conn, SqliteTransaction tx, string number)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE number=$n";
        cmd.AddParam("$n", number);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static long GetMemberSpend(SqliteConnection conn, SqliteTransaction tx, long memberId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT total_spend FROM members WHERE id=$id";
        cmd.AddParam("$id", memberId);
        var value = cmd.ExecuteScalar();
        if (value is null || value is DBNull) throw new InvalidOperationException("Member tidak ditemukan.");
        return Convert.ToInt64(value);
    }

    private static long KasbonPaid(SqliteConnection conn, SqliteTransaction tx, long saleId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(SUM(amount),0) FROM sale_payments WHERE sale_id=$id AND method='Kasbon'";
        cmd.AddParam("$id", saleId);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long CashPaid(SqliteConnection conn, SqliteTransaction tx, long saleId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT MAX(0, COALESCE((SELECT SUM(amount) FROM sale_payments
                WHERE sale_id = $id AND method = 'Tunai'),0) - change_amount)
            FROM sales WHERE id = $id
            """;
        cmd.AddParam("$id", saleId);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static Sale MapSale(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Number = r.GetString(r.GetOrdinal("number")),
        OperatorName = r.GetString(r.GetOrdinal("operator_name")),
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        Subtotal = r.GetInt64(r.GetOrdinal("subtotal")),
        ItemDiscountTotal = r.GetInt64(r.GetOrdinal("item_discount_total")),
        TransactionDiscount = r.GetInt64(r.GetOrdinal("transaction_discount")),
        MemberDiscount = r.GetInt64(r.GetOrdinal("member_discount")),
        DiscountLabel = r.GetString(r.GetOrdinal("discount_label")),
        TaxRate = decimal.TryParse(r.GetString(r.GetOrdinal("tax_rate")),
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var rate) ? rate : 0,
        TaxIncluded = r.GetInt64(r.GetOrdinal("tax_included")) != 0,
        TaxAmount = r.GetInt64(r.GetOrdinal("tax_amount")),
        Total = r.GetInt64(r.GetOrdinal("total")),
        PaidAmount = r.GetInt64(r.GetOrdinal("paid_amount")),
        ChangeAmount = r.GetInt64(r.GetOrdinal("change_amount")),
        PaymentMethod = r.GetString(r.GetOrdinal("payment_method")),
        PaymentDetail = r.GetString(r.GetOrdinal("payment_detail")),
        MemberId = r.IsDBNull(r.GetOrdinal("member_id")) ? null : r.GetInt64(r.GetOrdinal("member_id")),
        MemberName = r.GetString(r.GetOrdinal("member_name")),
        PointsEarned = r.GetInt64(r.GetOrdinal("points_earned")),
        PointsRedeemed = r.GetInt64(r.GetOrdinal("points_redeemed")),
        ShiftId = r.IsDBNull(r.GetOrdinal("shift_id")) ? null : r.GetInt64(r.GetOrdinal("shift_id")),
        CostTotal = r.GetInt64(r.GetOrdinal("cost_total")),
        Status = r.GetString(r.GetOrdinal("status")),
        Note = r.GetString(r.GetOrdinal("note")),
        Rounding = r.GetInt64(r.GetOrdinal("rounding")),
        VoucherCode = r.GetString(r.GetOrdinal("voucher_code")),
        VoucherDiscount = r.GetInt64(r.GetOrdinal("voucher_discount")),
        GiftCardAmount = r.GetInt64(r.GetOrdinal("gift_card_amount")),
        GiftCardCode = r.GetString(r.GetOrdinal("gift_card_code")),
        TierDiscount = r.GetInt64(r.GetOrdinal("tier_discount")),
        PromoDiscount = r.GetInt64(r.GetOrdinal("promo_discount")),
        PromoLabel = r.GetString(r.GetOrdinal("promo_label")),
        SyncUuid = r.GetString(r.GetOrdinal("sync_uuid")),
        OutletId = r.IsDBNull(r.GetOrdinal("outlet_id")) ? null : r.GetInt64(r.GetOrdinal("outlet_id"))
    };

    private static SaleItem MapItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        SaleId = r.GetInt64(r.GetOrdinal("sale_id")),
        ProductId = r.GetInt64(r.GetOrdinal("product_id")),
        UnitId = r.IsDBNull(r.GetOrdinal("unit_id")) ? null : r.GetInt64(r.GetOrdinal("unit_id")),
        UnitName = r.GetString(r.GetOrdinal("unit_name")), UnitFactor = r.GetInt64(r.GetOrdinal("unit_factor")),
        Barcode = r.GetString(r.GetOrdinal("barcode")),
        Name = r.GetString(r.GetOrdinal("name")),
        Qty = r.GetInt64(r.GetOrdinal("qty")),
        UnitPrice = r.GetInt64(r.GetOrdinal("unit_price")),
        UnitCost = r.GetInt64(r.GetOrdinal("unit_cost")),
        DiscountAmount = r.GetInt64(r.GetOrdinal("discount_amount")),
        LineTotal = r.GetInt64(r.GetOrdinal("line_total")),
        ReturnedQty = r.GetInt64(r.GetOrdinal("returned_qty")),
        RefundedAmount = r.GetInt64(r.GetOrdinal("refunded_amount")),
        IsStockless = r.GetInt64(r.GetOrdinal("is_stockless")) != 0
    };

}
