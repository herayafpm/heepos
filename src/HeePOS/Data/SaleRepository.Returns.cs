using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class SaleRepository
{
    public void VoidSale(long saleId, string reason)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.Validate(conn,tx);
        if(!OperatorSession.IsManager && !OperatorSession.HasApproval(conn,tx,"sale-correction"))
            throw new InvalidOperationException("Persetujuan pemilik diperlukan untuk retur/pembatalan.");


        Sale sale = LoadSale(conn, tx, saleId) ?? throw new InvalidOperationException("Transaksi tidak ditemukan.");
        if (sale.Status != "Completed") throw new InvalidOperationException("Transaksi ini sudah dibatalkan.");
        if (sale.Items.Any(i => i.ReturnedQty > 0))
            throw new InvalidOperationException("Transaksi yang sudah memiliki retur tidak dapat dibatalkan.");

        foreach (var item in sale.Items)
        {
            var current = ProductRepository.GetForUpdate(conn, tx, item.ProductId)
                ?? throw new InvalidOperationException("Produk tidak ditemukan.");
            if (item.IsStockless || current.IsStockless) continue;
            _ = checked(current.Stock + item.BaseQty);
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE products SET stock = stock + $q, updated_at = $u WHERE id = $id";
                cmd.AddParam("$q", item.BaseQty);
                cmd.AddParam("$u", Db.Iso(DateTime.Now));
                cmd.AddParam("$id", item.ProductId);
                cmd.ExecuteNonQuery();
            }

            StockBatchLedger.Restore(conn, tx, item, item.Qty);

            ProductRepository.InsertMovement(conn, item.ProductId, item.BaseQty, "void", sale.Number,
                item.UnitCost / item.UnitFactor, reason, tx);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE sales SET status = 'Voided', note = $note WHERE id = $id";
            cmd.AddParam("$note", reason);
            cmd.AddParam("$id", saleId);
            cmd.ExecuteNonQuery();
        }

        var shiftId = CashDrawerRepository.GetOpenShiftId(conn, tx);
        if (shiftId.HasValue)
        {
            var cash = CashPaid(conn, tx, saleId);
            if (cash > 0)
                CashDrawerRepository.AddMovement(conn, tx, shiftId.Value, "refund",
                    -Math.Min(cash, sale.Total), "Void " + sale.Number, Db.Iso(DateTime.Now));
        }
        if (sale.MemberId.HasValue)
            MemberCreditRepository.Reverse(conn, tx, sale.MemberId.Value, saleId, KasbonPaid(conn, tx, saleId), "Pembatalan", "Void " + sale.Number);
        if (sale.MemberId.HasValue)
        {
            MemberRepository.AddTransactionPoints(conn, tx, sale.MemberId.Value,
                -sale.PointsEarned, -sale.PointsRedeemed, -sale.Total, Db.Iso(DateTime.Now), reference: sale.Number, kind: "Pembatalan");
        }
        if (sale.GiftCardAmount > 0 && !string.IsNullOrWhiteSpace(sale.GiftCardCode))
            GiftCardRepository.Refund(conn, tx, sale.GiftCardCode, saleId, sale.GiftCardAmount, "Void " + sale.Number);

        AuditLog.Write(conn, tx, "sale.void", $"{sale.Number}, total {sale.Total:N0}, alasan: {reason}");
        EnqueueSaleAdjustment(conn, tx, sale, new LanSaleAdjustmentDto
        {
            Kind = "void", CreatedAt = DateTime.Now, RefundAmount = sale.Total, Note = reason ?? ""
        });
        tx.Commit();
        AppLog.Info("sale", $"void number={sale.Number} total={sale.Total} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");
    }

    public SaleReturn CreateReturn(long saleId, Dictionary<long, long> quantitiesBySaleItemId,
        bool restock, string note)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.Validate(conn,tx);
        if(!OperatorSession.IsManager && !OperatorSession.HasApproval(conn,tx,"sale-correction"))
            throw new InvalidOperationException("Persetujuan pemilik diperlukan untuk retur/pembatalan.");


        Sale sale = LoadSale(conn, tx, saleId) ?? throw new InvalidOperationException("Transaksi tidak ditemukan.");
        if (sale.Status != "Completed") throw new InvalidOperationException("Transaksi yang dibatalkan tidak bisa diretur.");
        if (quantitiesBySaleItemId.Any(pair => pair.Value < 0 || !sale.Items.Any(i => i.Id == pair.Key)))
            throw new InvalidOperationException("Barang atau jumlah retur tidak valid.");

        var selected = sale.Items
            .Where(i => quantitiesBySaleItemId.TryGetValue(i.Id, out var q) && q > 0)
            .Select(i => new { Item = i, Qty = quantitiesBySaleItemId[i.Id] })
            .ToList();

        if (selected.Count == 0) throw new InvalidOperationException("Pilih minimal satu barang untuk diretur.");

        foreach (var entry in selected)
        {
            if (entry.Qty > entry.Item.ReturnableQty)
                throw new InvalidOperationException($"Jumlah retur \"{entry.Item.Name}\" melebihi sisa yang bisa diretur.");
        }

        var previousRefund = sale.Items.Sum(i => i.RefundedAmount);
        var remainingRefund = Math.Max(0, sale.Total - previousRefund);
        var amounts = new Dictionary<long, long>();
        long refund = 0;
        foreach (var entry in selected)
        {
            var amount = Math.Min(remainingRefund, ReturnSettlement.ItemRefund(sale, entry.Item, entry.Qty));
            amounts[entry.Item.Id] = amount;
            refund += amount;
            remainingRefund -= amount;
        }

        var netCash = CashPaid(conn, tx, saleId);
        var totalRefunded = previousRefund + refund;
        var giftRefund = sale.GiftCardAmount > 0 && !string.IsNullOrWhiteSpace(sale.GiftCardCode)
            ? Math.Min(sale.GiftCardAmount, totalRefunded) - Math.Min(sale.GiftCardAmount, previousRefund)
            : 0;
        var cashRefund = Math.Min(netCash, totalRefunded) - Math.Min(netCash, previousRefund);
        cashRefund = Math.Max(0, Math.Min(cashRefund, refund - giftRefund));
        var saleReturn = new SaleReturn
        {
            SaleId = saleId,
            SaleNumber = sale.Number,
            CreatedAt = DateTime.Now,
            RefundAmount = refund,
            CashRefund = cashRefund,
            Restocked = restock,
            Note = note
        };

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO sale_returns(sale_id, created_at, refund_amount, restocked, note)
                VALUES($sale, $created, $refund, $restocked, $note)
                """;
            cmd.AddParam("$sale", saleId);
            cmd.AddParam("$created", Db.Iso(saleReturn.CreatedAt));
            cmd.AddParam("$refund", refund);
            cmd.AddParam("$restocked", restock ? 1 : 0);
            cmd.AddParam("$note", note);
            cmd.ExecuteNonQuery();
        }
        saleReturn.Id = LastId(conn, tx);

        foreach (var entry in selected)
        {
            var amount = amounts[entry.Item.Id];

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO sale_return_items(return_id, sale_item_id, name, qty, amount)
                    VALUES($ret, $item, $name, $qty, $amount)
                    """;
                cmd.AddParam("$ret", saleReturn.Id);
                cmd.AddParam("$item", entry.Item.Id);
                cmd.AddParam("$name", entry.Item.Name);
                cmd.AddParam("$qty", entry.Qty);
                cmd.AddParam("$amount", amount);
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE sale_items SET returned_qty = returned_qty + $q WHERE id = $id";
                cmd.AddParam("$q", entry.Qty);
                cmd.AddParam("$id", entry.Item.Id);
                cmd.ExecuteNonQuery();
            }

            var current = ProductRepository.GetForUpdate(conn, tx, entry.Item.ProductId)
                ?? throw new InvalidOperationException("Produk tidak ditemukan.");
            if (entry.Item.IsStockless || current.IsStockless)
            {
                // Jasa: hanya uang yang dikembalikan, tidak ada persediaan yang bergerak.
            }
            else if (restock)
            {
                _ = checked(current.Stock + checked(entry.Qty * entry.Item.UnitFactor));
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE products SET stock = stock + $q, updated_at = $u WHERE id = $id";
                    cmd.AddParam("$q", checked(entry.Qty * entry.Item.UnitFactor));
                    cmd.AddParam("$u", Db.Iso(DateTime.Now));
                    cmd.AddParam("$id", entry.Item.ProductId);
                    cmd.ExecuteNonQuery();
                }

                StockBatchLedger.Restore(conn, tx, entry.Item, entry.Qty);

                ProductRepository.InsertMovement(conn, entry.Item.ProductId, checked(entry.Qty * entry.Item.UnitFactor), "return",
                    sale.Number, entry.Item.UnitCost / entry.Item.UnitFactor, note, tx);
            }
            else
            {
                ProductRepository.InsertMovement(conn, entry.Item.ProductId, 0, "return-damaged",
                    sale.Number, entry.Item.UnitCost / entry.Item.UnitFactor, note, tx);
            }

            saleReturn.Items.Add(new SaleReturnItem
            {
                SaleItemId = entry.Item.Id,
                Name = entry.Item.Name,
                Qty = entry.Qty,
                Amount = amount
            });
        }

        if (sale.MemberId.HasValue)
            MemberRepository.ReverseReturnBenefits(conn, tx, sale, quantitiesBySaleItemId, previousRefund + refund);

        if (sale.MemberId.HasValue && refund > 0)
        {
            // Retur dikembalikan dulu ke tunai, sisanya mengurangi utang kasbon (bagian QRIS/transfer manual).
            var kasbonPaid = KasbonPaid(conn, tx, saleId);
            long Credited(long cumulative) => Math.Clamp(cumulative - netCash, 0, kasbonPaid);
            var reduce = Credited(previousRefund + refund) - Credited(previousRefund);
            MemberCreditRepository.Reverse(conn, tx, sale.MemberId.Value, saleId, reduce, "Retur", "Retur " + sale.Number);
        }

        var returnShift = CashDrawerRepository.GetOpenShiftId(conn, tx);
        if (giftRefund > 0 && !string.IsNullOrWhiteSpace(sale.GiftCardCode))
            GiftCardRepository.Refund(conn, tx, sale.GiftCardCode, saleId, giftRefund, "Retur " + sale.Number);
        if (returnShift.HasValue && refund > 0)
        {
            if (saleReturn.CashRefund > 0)
                CashDrawerRepository.AddMovement(conn, tx, returnShift.Value, "refund",
                    -saleReturn.CashRefund, "Retur " + sale.Number, Db.Iso(DateTime.Now));
        }

        AuditLog.Write(conn, tx, "sale.return", $"{sale.Number}, refund {refund:N0}, " +
            (restock ? "barang kembali ke stok" : "barang tidak kembali ke stok"));
        var adjustment = new LanSaleAdjustmentDto
        {
            Kind = "return", CreatedAt = saleReturn.CreatedAt, RefundAmount = refund,
            Restocked = restock, Note = note ?? ""
        };
        foreach (var entry in selected)
        {
            adjustment.Items.Add(new LanSaleAdjustmentItemDto
            {
                ItemIndex = sale.Items.FindIndex(i => i.Id == entry.Item.Id),
                Barcode = entry.Item.Barcode, Name = entry.Item.Name, Qty = entry.Qty,
                UnitFactor = entry.Item.UnitFactor, Amount = amounts[entry.Item.Id]
            });
        }
        EnqueueSaleAdjustment(conn, tx, sale, adjustment);
        tx.Commit();
        AppLog.Info("sale", $"return number={sale.Number} refund={saleReturn.RefundAmount} cash={saleReturn.CashRefund} restock={restock} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");

        return saleReturn;
    }

    private static void EnqueueSaleAdjustment(SqliteConnection conn, SqliteTransaction tx, Sale sale,
        LanSaleAdjustmentDto adjustment)
    {
        if (string.IsNullOrWhiteSpace(sale.SyncUuid)) return;
        adjustment.SaleSyncUuid = sale.SyncUuid;
        SyncRepository.EnqueueOutbox(conn, tx, "sale_adjustment", sale.SyncUuid,
            JsonSerializer.Serialize(adjustment));
    }

    public List<SaleReturn> GetReturns(DateTime from, DateTime to)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.*, s.number FROM sale_returns r
            JOIN sales s ON s.id = r.sale_id
            WHERE r.created_at >= $from AND r.created_at <= $to
            ORDER BY r.id DESC
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        using var reader = cmd.ExecuteReader();
        var list = new List<SaleReturn>();
        while (reader.Read())
        {
            list.Add(new SaleReturn
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                SaleId = reader.GetInt64(reader.GetOrdinal("sale_id")),
                SaleNumber = reader.GetString(reader.GetOrdinal("number")),
                CreatedAt = Db.ParseDate(reader.GetString(reader.GetOrdinal("created_at"))),
                RefundAmount = reader.GetInt64(reader.GetOrdinal("refund_amount")),
                Restocked = reader.GetInt64(reader.GetOrdinal("restocked")) != 0,
                Note = reader.GetString(reader.GetOrdinal("note"))
            });
        }
        return list;
    }
}
