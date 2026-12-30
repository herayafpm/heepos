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
    public static bool SaleExists(SqliteConnection conn, SqliteTransaction tx, string syncUuid)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
        cmd.AddParam("$u", syncUuid);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Menerapkan satu penjualan terminal ke database host secara idempoten berdasarkan sync_uuid.</summary>
    public static bool ApplyRemoteSale(SqliteConnection conn, SqliteTransaction tx, LanSaleDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Penjualan sinkronisasi tanpa UUID.");
        if (SaleExists(conn, tx, dto.SyncUuid)) return false;
        if (dto.Items.Count == 0) throw new InvalidOperationException($"Penjualan {dto.Number} tidak memiliki item.");

        var now = Db.Iso(DateTime.Now);
        var created = dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt;
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "INV-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM sales WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                number = number + "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }

        long? memberId = null;
        if (!string.IsNullOrWhiteSpace(dto.MemberCode))
        {
            using var findMember = conn.CreateCommand();
            findMember.Transaction = tx;
            findMember.CommandText = "SELECT id FROM members WHERE code=$c COLLATE NOCASE LIMIT 1";
            findMember.AddParam("$c", dto.MemberCode.Trim());
            if (findMember.ExecuteScalar() is long id) memberId = id;
        }
        long? shiftId = null;
        if (!string.IsNullOrWhiteSpace(dto.ShiftSyncUuid))
        {
            using var findShift = conn.CreateCommand();
            findShift.Transaction = tx;
            findShift.CommandText = "SELECT id FROM cash_shifts WHERE sync_uuid=$u LIMIT 1";
            findShift.AddParam("$u", dto.ShiftSyncUuid);
            if (findShift.ExecuteScalar() is long id) shiftId = id;
        }

        var outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long id) outletId = id;
        }
        ValidateRemoteSale(conn, tx, dto, memberId);
        var verifiedCostTotal = checked(dto.Items.Sum(i => i.UnitCost * i.Qty));

        using (var sale = conn.CreateCommand())
        {
            sale.Transaction = tx;
            sale.CommandText = """
                INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,member_discount,
                    discount_label,tax_rate,tax_included,tax_amount,total,paid_amount,change_amount,payment_method,
                    payment_detail,cost_total,status,note,member_id,member_name,points_earned,points_redeemed,
                    shift_id,operator_id,operator_name,rounding,voucher_code,voucher_discount,gift_card_amount,
                    gift_card_code,tier_discount,promo_discount,promo_label,sync_uuid,outlet_id)
                VALUES($number,$created,$subtotal,$itemDiscount,$trxDiscount,$memberDiscount,$discountLabel,$taxRate,
                    $taxIncluded,$taxAmount,$total,$paid,$change,$method,$detail,$cost,'Completed',$note,$member,
                    $memberName,$pointsEarned,$pointsRedeemed,$shift,NULL,$operatorName,$rounding,$voucherCode,
                    $voucherDiscount,$giftCardAmount,$giftCardCode,$tierDiscount,$promoDiscount,$promoLabel,$syncUuid,$outletId)
                """;
            sale.AddParam("$outletId", outletId);
            sale.AddParam("$shift", shiftId);
            sale.AddParam("$giftCardCode", dto.GiftCardAmount > 0 ? (dto.GiftCardCode ?? "").Trim().ToUpperInvariant() : "");
            sale.AddParam("$promoDiscount", dto.PromoDiscount);
            sale.AddParam("$promoLabel", dto.PromoLabel ?? "");
            sale.AddParam("$number", number); sale.AddParam("$created", Db.Iso(created));
            sale.AddParam("$subtotal", dto.Subtotal); sale.AddParam("$itemDiscount", dto.ItemDiscountTotal);
            sale.AddParam("$trxDiscount", dto.TransactionDiscount); sale.AddParam("$memberDiscount", dto.MemberDiscount);
            sale.AddParam("$discountLabel", dto.DiscountLabel ?? ""); sale.AddParam("$taxRate", string.IsNullOrWhiteSpace(dto.TaxRate) ? "0" : dto.TaxRate);
            sale.AddParam("$taxIncluded", dto.TaxIncluded ? 1 : 0); sale.AddParam("$taxAmount", dto.TaxAmount);
            sale.AddParam("$total", dto.Total); sale.AddParam("$paid", dto.PaidAmount); sale.AddParam("$change", dto.ChangeAmount);
            sale.AddParam("$method", dto.PaymentMethod); sale.AddParam("$detail", dto.PaymentDetail ?? "");
            sale.AddParam("$cost", verifiedCostTotal); sale.AddParam("$note", dto.Note ?? "");
            sale.AddParam("$member", memberId); sale.AddParam("$memberName", dto.MemberName ?? "");
            sale.AddParam("$pointsEarned", dto.PointsEarned); sale.AddParam("$pointsRedeemed", dto.PointsRedeemed);
            sale.AddParam("$operatorName", dto.OperatorName ?? ""); sale.AddParam("$rounding", dto.Rounding);
            sale.AddParam("$voucherCode", dto.VoucherCode ?? ""); sale.AddParam("$voucherDiscount", dto.VoucherDiscount);
            sale.AddParam("$giftCardAmount", dto.GiftCardAmount); sale.AddParam("$tierDiscount", dto.TierDiscount);
            sale.AddParam("$syncUuid", dto.SyncUuid);
            sale.ExecuteNonQuery();
        }
        long saleId;
        using (var id = conn.CreateCommand()) { id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()"; saleId = Convert.ToInt64(id.ExecuteScalar()); }

        foreach (var item in dto.Items)
        {
            Product? product = null;
            using (var find = conn.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText = "SELECT * FROM products WHERE barcode=$b";
                find.AddParam("$b", item.Barcode.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = "SELECT p.* FROM products p JOIN product_units u ON u.product_id=p.id WHERE u.barcode=$b LIMIT 1";
                find.AddParam("$b", item.Barcode.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = "SELECT * FROM products WHERE name=$n COLLATE NOCASE LIMIT 1";
                find.AddParam("$n", item.Name.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
                throw new InvalidOperationException($"Produk \"{item.Name}\" ({item.Barcode}) tidak ditemukan di host.");
            long? unitId = null;
            var factor = item.UnitFactor < 1 ? 1 : item.UnitFactor;
            if (!string.IsNullOrWhiteSpace(item.UnitName) && !item.UnitName.Equals(product.Unit, StringComparison.OrdinalIgnoreCase))
            {
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = "SELECT id FROM product_units WHERE product_id=$p AND name=$n COLLATE NOCASE LIMIT 1";
                unit.AddParam("$p", product.Id); unit.AddParam("$n", item.UnitName.Trim());
                if (unit.ExecuteScalar() is long unitValue) unitId = unitValue;
            }
            var stockless = item.IsStockless || product.IsStockless;
            using (var insert = conn.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO sale_items(sale_id,product_id,barcode,name,qty,unit_price,unit_cost,discount_amount,
                        line_total,returned_qty,unit_id,unit_name,unit_factor,is_stockless)
                    VALUES($sale,$product,$barcode,$name,$qty,$price,$cost,$discount,$total,0,$unitId,$unitName,$factor,$stockless)
                    """;
                insert.AddParam("$sale", saleId); insert.AddParam("$product", product.Id);
                insert.AddParam("$barcode", item.Barcode); insert.AddParam("$name", item.Name);
                insert.AddParam("$qty", item.Qty); insert.AddParam("$price", item.UnitPrice);
                insert.AddParam("$cost", item.UnitCost); insert.AddParam("$discount", item.DiscountAmount);
                insert.AddParam("$total", item.LineTotal);
                insert.AddParam("$unitId", unitId);
                insert.AddParam("$unitName", string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName);
                insert.AddParam("$factor", factor); insert.AddParam("$stockless", stockless ? 1 : 0);
                insert.ExecuteNonQuery();
            }
            if (stockless) continue;
            var baseQty = checked(item.Qty * factor);
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE products SET stock=stock-$q, updated_at=$now WHERE id=$id";
                update.AddParam("$q", baseQty); update.AddParam("$now", now); update.AddParam("$id", product.Id);
                update.ExecuteNonQuery();
            }
            long batchTotal;
            using (var b = conn.CreateCommand())
            {
                b.Transaction = tx;
                b.CommandText = "SELECT COALESCE(SUM(qty_remaining),0) FROM product_batches WHERE product_id=$p";
                b.AddParam("$p", product.Id);
                batchTotal = Convert.ToInt64(b.ExecuteScalar());
            }
            if (batchTotal >= baseQty) StockBatchLedger.Take(conn, tx, product.Id, baseQty);
            ProductRepository.InsertMovement(conn, product.Id, -baseQty, "sale-sync", number,
                product.CostPrice, "Sinkronisasi LAN dari terminal", tx);
        }

        if (dto.Payments.Count > 0)
        {
            var pay = conn.CreateCommand();
            pay.Transaction = tx;
            pay.CommandText = "INSERT INTO sale_payments(sale_id,method,amount,detail) VALUES($sale,$method,$amount,$detail)";
            var pSale = pay.Parameters.Add("$sale", SqliteType.Integer);
            var pMethod = pay.Parameters.Add("$method", SqliteType.Text);
            var pAmount = pay.Parameters.Add("$amount", SqliteType.Integer);
            var pDetail = pay.Parameters.Add("$detail", SqliteType.Text);
            foreach (var payment in dto.Payments)
            {
                pSale.Value = saleId; pMethod.Value = payment.Method; pAmount.Value = payment.Amount; pDetail.Value = payment.Detail ?? "";
                pay.ExecuteNonQuery();
            }
            pay.Dispose();
        }
        else
        {
            using var pay = conn.CreateCommand();
            pay.Transaction = tx;
            pay.CommandText = "INSERT INTO sale_payments(sale_id,method,amount,detail) VALUES($sale,$method,$amount,$detail)";
            pay.AddParam("$sale", saleId); pay.AddParam("$method", dto.PaymentMethod);
            pay.AddParam("$amount", dto.PaidAmount); pay.AddParam("$detail", dto.PaymentDetail ?? "");
            pay.ExecuteNonQuery();
        }

        if (!string.IsNullOrWhiteSpace(dto.VoucherCode) && dto.VoucherDiscount > 0)
        {
            var afterTier = Math.Max(0, dto.Subtotal - dto.TransactionDiscount - dto.MemberDiscount - dto.TierDiscount - dto.PromoDiscount);
            var quote = VoucherRepository.Quote(conn, tx, dto.VoucherCode, afterTier, memberId, created.Date)
                ?? throw new InvalidOperationException($"Voucher {dto.VoucherCode} tidak lagi berlaku di host.");
            if (quote.Discount != dto.VoucherDiscount)
                throw new InvalidOperationException($"Nilai voucher {dto.VoucherCode} berbeda di host.");
            VoucherRepository.Redeem(conn, tx, quote, saleId, memberId);
        }
        if (dto.GiftCardAmount > 0)
        {
            if (string.IsNullOrWhiteSpace(dto.GiftCardCode)) throw new InvalidOperationException("Gift card tanpa kode pada penjualan sinkronisasi.");
            var giftCode = dto.GiftCardCode.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(dto.GiftCardReservationId))
                GiftCardRepository.ConsumeReservation(conn, tx, giftCode, dto.GiftCardAmount, dto.GiftCardReservationId, saleId);
            else
                GiftCardRepository.Redeem(conn, tx, giftCode, saleId, dto.GiftCardAmount);
        }
        if (memberId.HasValue && (dto.PointsEarned != 0 || dto.PointsRedeemed != 0 || dto.Total > 0))
            MemberRepository.AddTransactionPoints(conn, tx, memberId.Value, dto.PointsEarned, dto.PointsRedeemed,
                dto.Total, now, validateRedemption: true, reference: number, kind: "Penjualan");
        var kasbonAmount = dto.Payments.Where(p => p.Method == "Kasbon").Sum(p => p.Amount);
        if (kasbonAmount > 0)
        {
            if (!memberId.HasValue) throw new InvalidOperationException("Pembayaran kasbon sinkronisasi tanpa member.");
            MemberCreditRepository.Charge(conn, tx, memberId.Value, saleId, kasbonAmount);
        }

        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,$d,$now)";
            inbox.AddParam("$u", "sale:" + dto.SyncUuid); inbox.AddParam("$d", "terminal"); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "sale", dto.SyncUuid, "upsert",
            new { number, total = dto.Total, from = "terminal" });
        return true;
    }

    /// <summary>
    /// Menerapkan retur/void penjualan terminal ke penjualan yang sudah tersinkron di host.
    /// Idempoten berdasarkan OperationId (disimpan di sync_inbox).
    /// </summary>
    public static bool ApplyRemoteSaleAdjustment(SqliteConnection conn, SqliteTransaction tx, LanSaleAdjustmentDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.OperationId))
            throw new InvalidOperationException("Retur/batal penjualan tanpa OperationId.");
        if (string.IsNullOrWhiteSpace(dto.SaleSyncUuid))
            throw new InvalidOperationException("Retur/batal penjualan tanpa UUID penjualan.");
        var operationUuid = "sale_adjustment:" + dto.OperationId.Trim();
        using (var applied = conn.CreateCommand())
        {
            applied.Transaction = tx;
            applied.CommandText = "SELECT 1 FROM sync_inbox WHERE operation_uuid=$u";
            applied.AddParam("$u", operationUuid);
            if (applied.ExecuteScalar() is not null) return true;
        }

        var now = Db.Iso(DateTime.Now);
        long saleId;
        string number;
        string status;
        long? memberId;
        long total, pointsEarned, pointsRedeemed;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id,number,status,member_id,total,points_earned,points_redeemed FROM sales WHERE sync_uuid=$u LIMIT 1";
            find.AddParam("$u", dto.SaleSyncUuid.Trim());
            using var r = find.ExecuteReader();
            if (!r.Read()) throw new InvalidOperationException($"Penjualan {dto.SaleSyncUuid} belum tersinkron di host.");
            saleId = r.GetInt64(0); number = r.GetString(1); status = r.GetString(2);
            memberId = r.IsDBNull(3) ? null : r.GetInt64(3);
            total = r.GetInt64(4); pointsEarned = r.GetInt64(5); pointsRedeemed = r.GetInt64(6);
        }

        var items = new List<HostSaleItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT id,product_id,barcode,name,qty,unit_cost,unit_factor,returned_qty,is_stockless,line_total
                FROM sale_items WHERE sale_id=$id ORDER BY id
                """;
            cmd.AddParam("$id", saleId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                items.Add(new HostSaleItem
                {
                    Id = r.GetInt64(0), ProductId = r.GetInt64(1), Barcode = r.GetString(2), Name = r.GetString(3),
                    Qty = r.GetInt64(4), UnitCost = r.GetInt64(5), UnitFactor = r.GetInt64(6),
                    ReturnedQty = r.GetInt64(7), IsStockless = r.GetInt64(8) != 0,
                    LineTotal = r.GetInt64(9)
                });
            }
        }

        var kind = (dto.Kind ?? "").Trim().ToLowerInvariant();
        var note = dto.Note ?? "";
        if (kind == "void")
        {
            if (status == "Voided")
            {
                RecordAdjustmentInbox(conn, tx, operationUuid, now);
                return true;
            }
            if (status != "Completed") throw new InvalidOperationException($"Penjualan {number} berstatus {status}, tidak dapat dibatalkan.");
            if (items.Any(i => i.ReturnedQty > 0))
                throw new InvalidOperationException($"Penjualan {number} sudah memiliki retur dan tidak dapat dibatalkan.");
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE sales SET status='Voided', note=$note WHERE id=$id";
                update.AddParam("$note", note); update.AddParam("$id", saleId);
                update.ExecuteNonQuery();
            }
            foreach (var item in items) RestoreHostStock(conn, tx, item, item.Qty, "void", number, note);
            if (memberId.HasValue)
            {
                MemberRepository.AddTransactionPoints(conn, tx, memberId.Value,
                    -pointsEarned, -pointsRedeemed, -total, now, reference: number, kind: "Pembatalan");
                long kasbonPaid;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT COALESCE(SUM(amount),0) FROM sale_payments WHERE sale_id=$id AND method='Kasbon'";
                    cmd.AddParam("$id", saleId);
                    kasbonPaid = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
                }
                if (kasbonPaid > 0)
                    MemberCreditRepository.Reverse(conn, tx, memberId.Value, saleId, kasbonPaid, "Pembatalan", "Void " + number);
            }
            AuditLog.Write(conn, tx, "sale.void.sync", $"{number}, alasan: {note}");
        }
        else if (kind == "return")
        {
            if (status != "Completed") throw new InvalidOperationException($"Penjualan {number} tidak dapat diretur (status {status}).");
            if (dto.Items.Count == 0) throw new InvalidOperationException($"Retur penjualan {number} tidak memiliki item.");
            long previousRefund;
            using (var prev = conn.CreateCommand())
            {
                prev.Transaction = tx;
                prev.CommandText = "SELECT COALESCE(SUM(refund_amount),0) FROM sale_returns WHERE sale_id=$id";
                prev.AddParam("$id", saleId);
                previousRefund = Convert.ToInt64(prev.ExecuteScalar() ?? 0L);
            }
            var previousReturned = items.ToDictionary(i => i.Id, i => i.ReturnedQty);
            var returnQuantities = new Dictionary<long, long>();
            long returnId;
            using (var insert = conn.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO sale_returns(sale_id,created_at,refund_amount,restocked,note)
                    VALUES($sale,$created,$refund,$restocked,$note)
                    """;
                insert.AddParam("$sale", saleId);
                insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
                insert.AddParam("$refund", Math.Max(0, dto.RefundAmount));
                insert.AddParam("$restocked", dto.Restocked ? 1 : 0);
                insert.AddParam("$note", note);
                insert.ExecuteNonQuery();
                insert.CommandText = "SELECT last_insert_rowid()";
                returnId = Convert.ToInt64(insert.ExecuteScalar());
            }
            foreach (var line in dto.Items)
            {
                if (line.ItemIndex < 0 || line.ItemIndex >= items.Count)
                    throw new InvalidOperationException($"Indeks item retur tidak valid pada penjualan {number}.");
                var item = items[line.ItemIndex];
                if (!string.IsNullOrWhiteSpace(line.Barcode) &&
                    !item.Barcode.Equals(line.Barcode.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Item retur tidak cocok dengan penjualan {number}.");
                if (line.Qty <= 0 || line.Qty > item.Qty - item.ReturnedQty)
                    throw new InvalidOperationException($"Jumlah retur tidak valid untuk {item.Name} pada penjualan {number}.");
                using (var update = conn.CreateCommand())
                {
                    update.Transaction = tx;
                    update.CommandText = "UPDATE sale_items SET returned_qty=returned_qty+$q WHERE id=$id";
                    update.AddParam("$q", line.Qty); update.AddParam("$id", item.Id);
                    update.ExecuteNonQuery();
                }
                using (var insert = conn.CreateCommand())
                {
                    insert.Transaction = tx;
                    insert.CommandText = """
                        INSERT INTO sale_return_items(return_id,sale_item_id,name,qty,amount)
                        VALUES($ret,$item,$name,$qty,$amount)
                        """;
                    insert.AddParam("$ret", returnId); insert.AddParam("$item", item.Id);
                    insert.AddParam("$name", string.IsNullOrWhiteSpace(line.Name) ? item.Name : line.Name);
                    insert.AddParam("$qty", line.Qty); insert.AddParam("$amount", Math.Max(0, line.Amount));
                    insert.ExecuteNonQuery();
                }
                item.ReturnedQty += line.Qty;
                returnQuantities[item.Id] = returnQuantities.GetValueOrDefault(item.Id) + line.Qty;
                if (!item.IsStockless)
                {
                    if (dto.Restocked) RestoreHostStock(conn, tx, item, line.Qty, "return", number, note);
                    else ProductRepository.InsertMovement(conn, item.ProductId, 0, "return-damaged", number,
                        item.UnitFactor <= 0 ? item.UnitCost : item.UnitCost / item.UnitFactor, note, tx);
                }
            }
            // Paritas finansial: poin/member spend dan kasbon mengikuti aturan lokal.
            if (memberId.HasValue)
            {
                var saleForBenefits = new Sale
                {
                    Id = saleId, Number = number, MemberId = memberId, Total = total,
                    PointsEarned = pointsEarned, PointsRedeemed = pointsRedeemed,
                    Items = items.Select(item => new SaleItem
                    {
                        Id = item.Id, Qty = item.Qty, LineTotal = item.LineTotal,
                        ReturnedQty = previousReturned[item.Id], UnitFactor = item.UnitFactor
                    }).ToList()
                };
                MemberRepository.ReverseReturnBenefits(conn, tx, saleForBenefits, returnQuantities,
                    previousRefund + Math.Max(0, dto.RefundAmount));
                long netCash, kasbonPaid;
                using (var pay = conn.CreateCommand())
                {
                    pay.Transaction = tx;
                    pay.CommandText = "SELECT COALESCE(SUM(amount),0) FROM sale_payments WHERE sale_id=$id AND method='Tunai'";
                    pay.AddParam("$id", saleId);
                    netCash = Math.Max(0, Convert.ToInt64(pay.ExecuteScalar() ?? 0L) - ChangeOfSale(conn, tx, saleId));
                    pay.CommandText = "SELECT COALESCE(SUM(amount),0) FROM sale_payments WHERE sale_id=$id AND method='Kasbon'";
                    kasbonPaid = Convert.ToInt64(pay.ExecuteScalar() ?? 0L);
                }
                long Credited(long cumulative) => Math.Clamp(cumulative - netCash, 0, kasbonPaid);
                var reduce = Credited(previousRefund + Math.Max(0, dto.RefundAmount)) - Credited(previousRefund);
                if (reduce > 0)
                    MemberCreditRepository.Reverse(conn, tx, memberId.Value, saleId, reduce, "Retur", "Retur " + number);
            }
            AuditLog.Write(conn, tx, "sale.return.sync", $"{number}, refund {dto.RefundAmount:N0}");
        }
        else
        {
            throw new InvalidOperationException($"Jenis penyesuaian penjualan tidak dikenal: {dto.Kind}.");
        }

        RecordAdjustmentInbox(conn, tx, operationUuid, now);
        SyncRepository.LogChange(conn, tx, "sale", dto.SaleSyncUuid, "upsert",
            new { number, adjustment = kind, from = "terminal" });
        return true;
    }

    private sealed class HostSaleItem
    {
        public long Id { get; init; }
        public long ProductId { get; init; }
        public string Barcode { get; init; } = "";
        public string Name { get; init; } = "";
        public long Qty { get; init; }
        public long UnitCost { get; init; }
        public long UnitFactor { get; init; }
        public long ReturnedQty { get; set; }
        public bool IsStockless { get; init; }
        public long LineTotal { get; init; }
    }

    private static long ChangeOfSale(SqliteConnection conn, SqliteTransaction tx, long saleId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT change_amount FROM sales WHERE id=$id";
        cmd.AddParam("$id", saleId);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static void RestoreHostStock(SqliteConnection conn, SqliteTransaction tx, HostSaleItem item,
        long qty, string movementType, string reference, string note)
    {
        if (item.IsStockless) return;
        var factor = item.UnitFactor < 1 ? 1 : item.UnitFactor;
        var baseQty = checked(qty * factor);
        using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = "UPDATE products SET stock=stock+$q, updated_at=$now WHERE id=$id";
            update.AddParam("$q", baseQty); update.AddParam("$now", Db.Iso(DateTime.Now)); update.AddParam("$id", item.ProductId);
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidOperationException($"Produk item {item.Name} tidak ditemukan di host.");
        }
        StockBatchLedger.Restore(conn, tx, new SaleItem
        {
            Id = item.Id, ProductId = item.ProductId, Barcode = item.Barcode, Name = item.Name,
            Qty = item.Qty, UnitCost = item.UnitCost, UnitFactor = factor,
            ReturnedQty = movementType == "return" ? item.ReturnedQty - qty : item.ReturnedQty,
            IsStockless = item.IsStockless
        }, qty);
        ProductRepository.InsertMovement(conn, item.ProductId, baseQty, movementType, reference,
            item.UnitCost / factor, note, tx);
    }

    private static void RecordAdjustmentInbox(SqliteConnection conn, SqliteTransaction tx, string operationUuid, string now)
    {
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", operationUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
    }

    private static void ValidateRemoteSale(SqliteConnection conn, SqliteTransaction tx, LanSaleDto dto, long? memberId)
    {
        if (string.IsNullOrWhiteSpace(dto.PaymentMethod))
            throw new InvalidOperationException("Metode pembayaran penjualan sinkronisasi kosong.");
        if (!decimal.TryParse(dto.TaxRate ?? "0", NumberStyles.Number, CultureInfo.InvariantCulture, out var taxRate) ||
            taxRate < 0 || taxRate > 100)
            throw new InvalidOperationException("Tarif pajak penjualan sinkronisasi tidak valid.");
        if (dto.Items.Any(i => i.Qty <= 0 || i.UnitPrice < 0 || i.UnitCost < 0 || i.DiscountAmount < 0 ||
                               i.UnitFactor < 1 || i.DiscountAmount > checked(i.UnitPrice * i.Qty) ||
                               i.LineTotal != checked(i.UnitPrice * i.Qty - i.DiscountAmount)))
            throw new InvalidOperationException("Jumlah, harga, atau diskon barang sinkronisasi tidak valid.");
        var computedCost = checked(dto.Items.Sum(i => i.UnitCost * i.Qty));
        if (dto.CostTotal < 0 || (dto.CostTotal != 0 && dto.CostTotal != computedCost))
            throw new InvalidOperationException("Total biaya barang sinkronisasi tidak valid.");
        if (dto.PointsEarned < 0 || dto.PointsRedeemed < 0)
            throw new InvalidOperationException("Poin transaksi sinkronisasi tidak valid.");
        if (!memberId.HasValue && (dto.PointsEarned != 0 || dto.PointsRedeemed != 0 ||
                                   dto.MemberDiscount != 0 || dto.TierDiscount != 0))
            throw new InvalidOperationException("Diskon atau poin member membutuhkan member yang valid.");
        if (memberId.HasValue)
        {
            var rules = LoyaltyRules.Read(conn, tx);
            long spend;
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT COALESCE(total_spend,0) FROM members WHERE id=$id";
                cmd.AddParam("$id", memberId.Value);
                spend = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
            }
            var tier = MemberTierRepository.Resolve(conn, tx, spend);
            var expectedPoints = checked(rules.Earn(dto.Total) * tier.PointMultiplier / 10);
            if (dto.PointsEarned != expectedPoints || dto.MemberDiscount != rules.Discount(dto.PointsRedeemed))
                throw new InvalidOperationException("Poin atau diskon member pada penjualan sinkronisasi tidak sesuai aturan host.");
        }

        var sale = new Sale
        {
            Subtotal = dto.Subtotal, ItemDiscountTotal = dto.ItemDiscountTotal,
            TransactionDiscount = dto.TransactionDiscount, MemberDiscount = dto.MemberDiscount,
            TierDiscount = dto.TierDiscount, PromoDiscount = dto.PromoDiscount,
            VoucherDiscount = dto.VoucherDiscount, GiftCardAmount = dto.GiftCardAmount,
            TaxRate = taxRate, TaxIncluded = dto.TaxIncluded, TaxAmount = dto.TaxAmount,
            Rounding = dto.Rounding, Total = dto.Total,
            Items = dto.Items.Select(i => new SaleItem
            {
                Qty = i.Qty, UnitPrice = i.UnitPrice, UnitCost = i.UnitCost,
                DiscountAmount = i.DiscountAmount, LineTotal = i.LineTotal, UnitFactor = i.UnitFactor
            }).ToList(),
            Payments = dto.Payments.Select(p => new SalePayment
            {
                Method = p.Method, Amount = p.Amount, Detail = p.Detail ?? ""
            }).ToList()
        };
        if (sale.Payments.Count == 0)
            sale.Payments.Add(new SalePayment { Method = dto.PaymentMethod, Amount = dto.PaidAmount, Detail = dto.PaymentDetail ?? "" });
        SaleTotals.Verify(sale);
        var expectedChange = PaymentSettlement.CalculateChange(sale.Total, sale.Payments);
        if (dto.PaidAmount != sale.Payments.Sum(p => p.Amount) || dto.ChangeAmount != expectedChange)
            throw new InvalidOperationException("Pembayaran atau kembalian penjualan sinkronisasi tidak sesuai total.");

        if (dto.VoucherDiscount > 0 && string.IsNullOrWhiteSpace(dto.VoucherCode))
            throw new InvalidOperationException("Potongan voucher tanpa kode pada penjualan sinkronisasi.");
        var giftCardPayments = sale.Payments.Where(p => p.Method == "Gift Card").Sum(p => p.Amount);
        if (dto.GiftCardAmount != giftCardPayments)
            throw new InvalidOperationException("Nominal gift card tidak sesuai rincian pembayaran.");
        if (dto.GiftCardAmount > 0)
        {
            if (string.IsNullOrWhiteSpace(dto.GiftCardCode))
                throw new InvalidOperationException("Gift card tanpa kode pada penjualan sinkronisasi.");
            using var exists = conn.CreateCommand();
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM gift_cards WHERE code=$c COLLATE NOCASE";
            exists.AddParam("$c", dto.GiftCardCode.Trim().ToUpperInvariant());
            if (Convert.ToInt64(exists.ExecuteScalar()) == 0)
                throw new InvalidOperationException($"Gift card {dto.GiftCardCode} tidak ditemukan di host.");
        }
    }
}
