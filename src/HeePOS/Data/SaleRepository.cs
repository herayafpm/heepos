using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class SaleRepository
{
    public string NextNumber(SqliteConnection conn, SqliteTransaction tx, DateTime? date = null)
        => DocumentNumbers.Next(conn, tx, "INV", date ?? DateTime.Now);

    private static string? ReadSetting(SqliteConnection conn, SqliteTransaction tx, string key)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
        cmd.AddParam("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public Sale CreateSale(Sale sale)
    {
        if (sale.Total <= 0)
            throw new InvalidOperationException("Total transaksi harus lebih dari nol. Periksa harga dan diskon keranjang.");
        if (sale.PointsEarned < 0 || sale.PointsRedeemed < 0 ||
            (!sale.MemberId.HasValue && (sale.PointsEarned != 0 || sale.PointsRedeemed != 0)))
            throw new InvalidOperationException("Poin transaksi tidak valid.");
        if (sale.Items.Count == 0 || sale.Items.Any(i => i.Qty <= 0 || i.UnitPrice < 0 ||
                i.UnitFactor < 1 || i.UnitCost < 0 || i.DiscountAmount < 0 ||
                i.DiscountAmount > checked(i.UnitPrice * i.Qty) ||
                i.LineTotal != checked(i.UnitPrice * i.Qty - i.DiscountAmount)))
            throw new InvalidOperationException("Jumlah, harga, atau diskon barang tidak valid.");

        SaleTotals.Verify(sale);

        if (sale.Payments.Count == 0)
            sale.Payments.Add(new SalePayment { Method = sale.PaymentMethod, Amount = sale.PaidAmount,
                Detail = sale.PaymentDetail });
        sale.ChangeAmount = PaymentSettlement.CalculateChange(sale.Total, sale.Payments);
        sale.PaidAmount = sale.Payments.Sum(p => p.Amount);
        sale.PaymentMethod = sale.Payments.Count > 1 ? "Campuran" : sale.Payments[0].Method;
        var giftCardAmount = sale.Payments.Where(p => p.Method == "Gift Card").Sum(p => p.Amount);
        if (giftCardAmount > 0 && string.IsNullOrWhiteSpace(sale.GiftCardCode))
            throw new InvalidOperationException("Kode gift card wajib diisi untuk pembayaran Gift Card.");
        var giftReservationId = !sale.FromSync && giftCardAmount > 0
            ? LanSyncService.ReserveGiftCardForPayment(sale.GiftCardCode, giftCardAmount)
            : null;
        try
        {
            return CreateSaleCore(sale, giftReservationId);
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(giftReservationId))
                LanSyncService.ReleaseGiftCardReservation(giftReservationId);
            throw;
        }
    }

    private Sale CreateSaleCore(Sale sale, string? giftReservationId)
    {
        if (sale.Rounding != 0 && (sale.Payments.Count != 1 || sale.Payments[0].Method != "Tunai"))
            throw new InvalidOperationException("Pembulatan hanya berlaku untuk pembayaran tunai penuh.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();

        OperatorSession.Validate(conn, tx);
        if (!OperatorSession.IsManager && !OperatorSession.HasApproval(conn,tx,"discount-checkout") && (sale.TransactionDiscount > 0 || sale.Items.Any(i => i.DiscountAmount > 0)))
            throw new InvalidOperationException("Diskon manual hanya dapat diberikan pemilik.");

        if (sale.ShiftId.HasValue)
            CashDrawerRepository.EnsureOpenShift(conn, tx, sale.ShiftId.Value);
        var cashToDrawer = checked(sale.Payments.Where(p => p.Method == "Tunai").Sum(p => p.Amount) - sale.ChangeAmount);
        if (cashToDrawer > 0 && !sale.ShiftId.HasValue)
        {
            sale.ShiftId = CashDrawerRepository.GetOpenShiftId(conn, tx)
                ?? throw new InvalidOperationException("Buka shift kas di menu Kas sebelum menerima pembayaran tunai.");
        }

        CartDraftRepository.Clear(conn, tx);
        if (sale.HeldCartId.HasValue)
            HeldCartRepository.Consume(conn, tx, sale.HeldCartId.Value, sale.HeldCartRevision);

        if (sale.MemberId.HasValue && sale.LoyaltyPolicy is not null)
        {
            var rules = LoyaltyRules.Read(conn, tx);
            var tierPolicy = MemberTierRepository.Resolve(conn, tx, GetMemberSpend(conn, tx, sale.MemberId.Value));
            var expectedPoints = checked(rules.Earn(sale.Total) * tierPolicy.PointMultiplier / 10);
            if (rules != sale.LoyaltyPolicy || sale.PointsEarned != expectedPoints ||
                sale.MemberDiscount != rules.Discount(sale.PointsRedeemed))
                throw new InvalidOperationException("Aturan poin berubah. Muat ulang kasir dan periksa kembali penukaran poin.");
        }
        sale.OperatorName = string.IsNullOrWhiteSpace(sale.OperatorName)
            ? OperatorSession.Current?.Name ?? "Pemilik lokal" : sale.OperatorName;
        if (sale.FromSync)
        {
            if (sale.CreatedAt == default) sale.CreatedAt = DateTime.Now;
            if (string.IsNullOrWhiteSpace(sale.Number))
                sale.Number = NextNumber(conn, tx, sale.CreatedAt);
            else if (SaleNumberExists(conn, tx, sale.Number))
            {
                var suffix = "-" + (SyncRepository.DeviceId(conn, tx).Replace("-", "")[..Math.Min(6, SyncRepository.DeviceId(conn, tx).Replace("-", "").Length)]);
                sale.Number += suffix;
                if (SaleNumberExists(conn, tx, sale.Number)) sale.Number = NextNumber(conn, tx, sale.CreatedAt);
            }
            if (string.IsNullOrWhiteSpace(sale.SyncUuid)) sale.SyncUuid = SyncIds.NewUuid();
        }
        else
        {
            sale.CreatedAt = DateTime.Now;
            sale.Number = NextNumber(conn, tx, sale.CreatedAt);
        }
        sale.Status = "Completed";
        sale.CostTotal = sale.Items.Sum(i => i.UnitCost * i.Qty);

        var batchAllocations = new Dictionary<SaleItem, List<BatchTake>>();
        foreach (var item in sale.Items)
        {
            var product = ProductRepository.GetForUpdate(conn, tx, item.ProductId)
                ?? throw new InvalidOperationException($"Produk \"{item.Name}\" tidak ditemukan.");
            if (!product.IsActive)
                throw new InvalidOperationException($"Produk \"{product.Name}\" sudah nonaktif. Hapus dari keranjang.");
            var hasPlu = item.IsScalePrice && !string.IsNullOrWhiteSpace(product.ScalePlu) && !item.UnitId.HasValue;
            // Per-kg weighed label: price covers item.UnitFactor grams, stock is deducted in grams.
            var kgScale = hasPlu && item.UnitFactor > 1 && ScaleBarcode.IsKgPricing(ReadSetting(conn, tx, ScaleBarcode.PricePerSetting));
            // Price-mode label on a gram-based product: stock is deducted in the grams the price buys.
            var priceScale = hasPlu && !kgScale && item.UnitFactor > 1 && ScaleBarcode.IsGramUnit(product.Unit);
            if (kgScale)
            {
                if (item.UnitPrice != ScaleBarcode.WeightLinePrice(item.UnitFactor, product.SellPrice))
                    throw new InvalidOperationException("Harga timbangan per kg berubah. Scan ulang label sebelum membayar.");
            }
            else if (priceScale)
            {
                var kgSetting = ScaleBarcode.IsKgPricing(ReadSetting(conn, tx, ScaleBarcode.PricePerSetting));
                if (item.UnitFactor != ScaleBarcode.GramsForPrice(item.UnitPrice, product.SellPrice, kgSetting))
                    throw new InvalidOperationException("Harga atau berat timbangan berubah. Scan ulang label sebelum membayar.");
            }
            else
                ProductUnitRepository.Validate(conn, tx, product, item.UnitId, item.UnitFactor, item.UnitName);
            var regularPrice = item.UnitId.HasValue ? ProductUnitRepository.Get(conn, tx, item.UnitId.Value)!.SellPrice : product.SellPrice;
            var scalePriced = kgScale || priceScale || hasPlu && item.UnitPrice > 0;
            if (!scalePriced && item.UnitPrice != RetailPricing.Price(conn, tx, product.Id, item.UnitId, item.Qty, sale.MemberId.HasValue, regularPrice, sale.CreatedAt.Date))
                throw new InvalidOperationException("Harga grosir/promo berubah. Muat ulang keranjang sebelum membayar.");
            if (string.IsNullOrEmpty(item.UnitName)) item.UnitName = product.Unit;
            if (item.UnitCost != checked(product.CostPrice * item.UnitFactor))
                throw new InvalidOperationException($"Harga atau biaya \"{product.Name}\" berubah. Hapus barang lalu scan ulang sebelum membayar.");
            item.IsStockless = product.IsStockless;
            if (item.IsStockless) continue;
            if (!sale.FromSync && product.Stock < item.BaseQty)
                throw new InvalidOperationException(
                    $"Stok \"{product.Name}\" tidak cukup. Tersedia {product.Stock:N0} {product.Unit}.");

            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE products SET stock = stock - $q, updated_at = $u WHERE id = $id";
                update.AddParam("$q", item.BaseQty);
                update.AddParam("$u", Db.Iso(DateTime.Now));
                update.AddParam("$id", item.ProductId);
                update.ExecuteNonQuery();
            }

            if (sale.FromSync && product.Stock < item.BaseQty)
            {
                // Penjualan offline terminal tetap dicatat; stok host dapat negatif sampai opname.
                batchAllocations[item] = new List<BatchTake>();
            }
            else
            {
                batchAllocations[item] = StockBatchLedger.Take(conn, tx, item.ProductId, item.BaseQty);
            }

            ProductRepository.InsertMovement(conn, item.ProductId, -item.BaseQty, "sale", sale.Number,
                product.CostPrice, "", tx);
        }

        sale.PaymentDetail = string.Join(" + ", sale.Payments.Select(p => $"{p.Method} {p.Amount:N0} {p.Detail}"));
        sale.GiftCardAmount = sale.Payments.Where(p => p.Method == "Gift Card").Sum(p => p.Amount);
        if (sale.GiftCardAmount > 0 && string.IsNullOrWhiteSpace(sale.GiftCardCode))
            throw new InvalidOperationException("Kode gift card wajib diisi untuk pembayaran Gift Card.");
        if (sale.GiftCardAmount > 0 && sale.Payments.Count(p => p.Method == "Gift Card") > 1)
            throw new InvalidOperationException("Pembayaran Gift Card hanya satu baris.");

        var promoLines = sale.Items.Where(i => i.UnitFactor == 1)
            .Select(i => new PromoLine(i.ProductId, i.Qty, i.UnitPrice)).ToList();
        var promoCalculation = BundlePromoRepository.Calculate(conn, tx, promoLines, sale.CreatedAt.Date);
        if (promoCalculation.Discount != sale.PromoDiscount)
            throw new InvalidOperationException("Promo bundle/buy X get Y berubah. Muat ulang keranjang sebelum membayar.");
        sale.PromoLabel = sale.PromoDiscount > 0 ? promoCalculation.Label : "";

        if (sale.VoucherCode.Length > 0)
        {
            var afterTier = Math.Max(0, sale.Subtotal - sale.TransactionDiscount - sale.MemberDiscount - sale.TierDiscount - sale.PromoDiscount);
            var quote = VoucherRepository.Quote(conn, tx, sale.VoucherCode, afterTier, sale.MemberId, sale.CreatedAt.Date)
                ?? throw new InvalidOperationException("Voucher tidak memberikan potongan untuk transaksi ini.");
            if (quote.Discount != sale.VoucherDiscount)
                throw new InvalidOperationException("Nilai voucher berubah. Muat ulang keranjang sebelum membayar.");
        }
        else if (sale.VoucherDiscount != 0)
        {
            throw new InvalidOperationException("Kode voucher wajib diisi untuk potongan voucher.");
        }

        if (sale.MemberId.HasValue)
        {
            var afterDiscount = Math.Max(0, sale.Subtotal - sale.TransactionDiscount - sale.MemberDiscount);
            var tier = MemberTierRepository.Resolve(conn, tx, GetMemberSpend(conn, tx, sale.MemberId.Value));
            var expectedTier = Money.Round(afterDiscount * (decimal)tier.DiscountPercent / 100m);
            if (expectedTier != sale.TierDiscount)
                throw new InvalidOperationException("Diskon tier member berubah. Muat ulang keranjang sebelum membayar.");
        }
        else if (sale.TierDiscount != 0)
        {
            throw new InvalidOperationException("Diskon tier hanya berlaku untuk member.");
        }
        if (string.IsNullOrWhiteSpace(sale.SyncUuid)) sale.SyncUuid = SyncIds.NewUuid();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO sales(number, created_at, subtotal, item_discount_total, transaction_discount,
                    member_discount, discount_label, tax_rate, tax_included, tax_amount, total,
                    paid_amount, change_amount, payment_method, payment_detail, cost_total, status,
                    note, member_id, member_name, points_earned, points_redeemed, shift_id, operator_id, operator_name, rounding,
                    voucher_code, voucher_discount, gift_card_amount, gift_card_code, tier_discount, promo_discount, promo_label, sync_uuid, outlet_id)
                VALUES($number, $created, $subtotal, $itemDiscount, $trxDiscount, $memberDiscount,
                    $discountLabel, $taxRate, $taxIncluded, $taxAmount, $total, $paid, $change,
                    $method, $detail, $cost, 'Completed', $note, $member, $memberName,
                    $pointsEarned, $pointsRedeemed, $shift, $operatorId, $operatorName, $rounding,
                    $voucherCode, $voucherDiscount, $giftCardAmount, $giftCardCode, $tierDiscount, $promoDiscount, $promoLabel, $syncUuid, $outletId)
                """;
            sale.OutletId = sale.OutletId is > 0 ? sale.OutletId : OutletRepository.GetCurrentId(conn, tx);
            cmd.AddParam("$outletId", sale.OutletId);
            cmd.AddParam("$promoDiscount", sale.PromoDiscount);
            cmd.AddParam("$promoLabel", sale.PromoLabel ?? "");
            cmd.AddParam("$voucherCode", sale.VoucherCode.Trim());
            cmd.AddParam("$voucherDiscount", sale.VoucherDiscount);
            cmd.AddParam("$giftCardAmount", sale.GiftCardAmount);
            cmd.AddParam("$giftCardCode", sale.GiftCardAmount > 0 ? (sale.GiftCardCode ?? "").Trim().ToUpperInvariant() : "");
            cmd.AddParam("$tierDiscount", sale.TierDiscount);
            cmd.AddParam("$syncUuid", sale.SyncUuid);
            cmd.AddParam("$operatorId", OperatorSession.Current?.Id);
            cmd.AddParam("$operatorName", OperatorSession.Current?.Name ?? "Pemilik lokal");
            cmd.AddParam("$rounding", sale.Rounding);
            cmd.AddParam("$number", sale.Number);
            cmd.AddParam("$created", Db.Iso(sale.CreatedAt));
            cmd.AddParam("$subtotal", sale.Subtotal);
            cmd.AddParam("$itemDiscount", sale.ItemDiscountTotal);
            cmd.AddParam("$trxDiscount", sale.TransactionDiscount);
            cmd.AddParam("$memberDiscount", sale.MemberDiscount);
            cmd.AddParam("$discountLabel", sale.DiscountLabel);
            cmd.AddParam("$taxRate", sale.TaxRate.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cmd.AddParam("$taxIncluded", sale.TaxIncluded ? 1 : 0);
            cmd.AddParam("$taxAmount", sale.TaxAmount);
            cmd.AddParam("$total", sale.Total);
            cmd.AddParam("$paid", sale.PaidAmount);
            cmd.AddParam("$change", sale.ChangeAmount);
            cmd.AddParam("$method", sale.PaymentMethod);
            cmd.AddParam("$detail", sale.PaymentDetail);
            cmd.AddParam("$cost", sale.CostTotal);
            cmd.AddParam("$note", sale.Note);
            cmd.AddParam("$member", sale.MemberId);
            cmd.AddParam("$memberName", sale.MemberName);
            cmd.AddParam("$pointsEarned", sale.PointsEarned);
            cmd.AddParam("$pointsRedeemed", sale.PointsRedeemed);
            cmd.AddParam("$shift", sale.ShiftId);
            cmd.ExecuteNonQuery();
        }

        var saleId = LastId(conn, tx);
        if (sale.VoucherCode.Length > 0 && sale.VoucherDiscount > 0)
        {
            var afterTier = Math.Max(0, sale.Subtotal - sale.TransactionDiscount - sale.MemberDiscount - sale.TierDiscount - sale.PromoDiscount);
            var quote = VoucherRepository.Quote(conn, tx, sale.VoucherCode, afterTier, sale.MemberId, sale.CreatedAt.Date)
                ?? throw new InvalidOperationException("Voucher tidak dapat dipakai.");
            VoucherRepository.Redeem(conn, tx, quote, saleId, sale.MemberId);
        }
        if (sale.GiftCardAmount > 0)
        {
            var giftCardCode = (sale.GiftCardCode ?? "").Trim().ToUpperInvariant();
            var balance = GiftCardRepository.Redeem(conn, tx, giftCardCode, saleId, sale.GiftCardAmount);
            if (!string.IsNullOrWhiteSpace(giftReservationId))
                GiftCardRepository.SaveSaleReservationId(conn, tx, saleId, giftReservationId);
            using var noteCmd = conn.CreateCommand();
            noteCmd.Transaction = tx;
            noteCmd.CommandText = "UPDATE sales SET note=$note WHERE id=$id";
            noteCmd.AddParam("$note", string.IsNullOrWhiteSpace(sale.Note) ? $"Gift card {giftCardCode} sisa {balance:N0}" : sale.Note);
            noteCmd.AddParam("$id", saleId);
            noteCmd.ExecuteNonQuery();
        }
        var itemIds = new List<(SaleItem Item, long Id)>();

        foreach (var item in sale.Items)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO sale_items(sale_id, product_id, barcode, name, qty, unit_price, unit_cost,
                    discount_amount, line_total, returned_qty, unit_id, unit_name, unit_factor, is_stockless)
                VALUES($sale, $product, $barcode, $name, $qty, $price, $cost, $discount, $total, 0, $unitId, $unitName, $factor, $stockless)
                """;
            cmd.AddParam("$sale", saleId);
            cmd.AddParam("$product", item.ProductId);
            cmd.AddParam("$barcode", item.Barcode);
            cmd.AddParam("$name", item.Name);
            cmd.AddParam("$qty", item.Qty);
            cmd.AddParam("$unitId", item.UnitId); cmd.AddParam("$unitName", item.UnitName); cmd.AddParam("$factor", item.UnitFactor);
            cmd.AddParam("$price", item.UnitPrice);
            cmd.AddParam("$cost", item.UnitCost);
            cmd.AddParam("$discount", item.DiscountAmount);
            cmd.AddParam("$total", item.LineTotal);
            cmd.AddParam("$stockless", item.IsStockless ? 1 : 0);
            cmd.ExecuteNonQuery();
            var itemId = LastId(conn, tx);
            itemIds.Add((item, itemId));
            if (!item.IsStockless)
                StockBatchLedger.SaveAllocation(conn, tx, itemId, batchAllocations[item]);
        }

        using (var pay = conn.CreateCommand())
        {
            pay.Transaction = tx;
            pay.CommandText = """
                INSERT INTO sale_payments(sale_id, method, amount, detail) VALUES($sale, $method, $amount, $detail)
                """;
            var pSale = pay.Parameters.Add("$sale", SqliteType.Integer);
            var pMethod = pay.Parameters.Add("$method", SqliteType.Text);
            var pAmount = pay.Parameters.Add("$amount", SqliteType.Integer);
            var pDetail = pay.Parameters.Add("$detail", SqliteType.Text);
            foreach (var payment in sale.Payments)
            {
                pSale.Value = saleId;
                pMethod.Value = payment.Method;
                pAmount.Value = payment.Amount;
                pDetail.Value = payment.Detail;
                pay.ExecuteNonQuery();
            }
        }

        if (sale.MemberId.HasValue)
        {
            MemberRepository.AddTransactionPoints(conn, tx, sale.MemberId.Value,
                sale.PointsEarned, sale.PointsRedeemed, sale.Total, Db.Iso(DateTime.Now), validateRedemption: true, reference: sale.Number, kind: "Penjualan");
        }

        if (sale.Payments.Any(p => p.Method == "Kasbon"))
        {
            if (!sale.MemberId.HasValue) throw new InvalidOperationException("Kasbon memerlukan member pelanggan.");
            MemberCreditRepository.Charge(conn, tx, sale.MemberId.Value, saleId, sale.Payments.Where(p => p.Method == "Kasbon").Sum(p => p.Amount));
            sale.CreditBalanceAfter = MemberCreditRepository.GetBalance(conn, tx, sale.MemberId.Value);
        }

        if (cashToDrawer > 0)
        {
            CashDrawerRepository.AddMovement(conn, tx, sale.ShiftId!.Value, "sale",
                cashToDrawer, sale.Number, Db.Iso(DateTime.Now));
        }

        AuditLog.Write(conn, tx, "sale.completed", $"{sale.Number}, total {sale.Total:N0}, {sale.PaymentMethod}");
        SyncRepository.LogChange(conn, tx, "sale", sale.SyncUuid, "upsert",
            new { number = sale.Number, total = sale.Total, created_at = Db.Iso(sale.CreatedAt), terminal = sale.FromSync });
        tx.Commit();
        AppLog.Info("sale", $"completed number={sale.Number} total={sale.Total} method={sale.PaymentMethod} items={sale.Items.Count} operator={sale.OperatorName}");
        sale.Id = saleId;
        foreach (var entry in itemIds) entry.Item.Id = entry.Id;
        return sale;
    }

    public List<Sale> GetSales(DateTime from, DateTime to, string query = "", int limit = 500, long? beforeId = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        var q = query.Trim();
        cmd.CommandText = """
            SELECT * FROM sales
            WHERE created_at >= $from AND created_at < $to
              AND id < $before
              AND ($q = '' OR number LIKE $like OR payment_method LIKE $like
                   OR EXISTS(SELECT 1 FROM sale_items si WHERE si.sale_id = sales.id AND si.name LIKE $like))
            ORDER BY id DESC LIMIT $limit
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        cmd.AddParam("$q", q);
        cmd.AddParam("$like", $"%{q}%");
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 1001));
        cmd.AddParam("$before", beforeId ?? long.MaxValue);

        using var reader = cmd.ExecuteReader();
        var list = new List<Sale>();
        while (reader.Read()) list.Add(MapSale(reader));
        return list;
    }

    public List<Sale> GetRecent(int limit = 100)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM sales ORDER BY id DESC LIMIT $limit";
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<Sale>();
        while (reader.Read()) list.Add(MapSale(reader));
        return list;
    }

    public Sale? GetSale(long id)
    {
        using var conn = Db.Open();
        Sale? sale;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM sales WHERE id = $id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            sale = MapSale(reader);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT si.*, COALESCE((SELECT SUM(amount) FROM sale_return_items WHERE sale_item_id = si.id),0) AS refunded_amount FROM sale_items si WHERE sale_id = $id ORDER BY id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) sale.Items.Add(MapItem(reader));
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM sale_payments WHERE sale_id = $id ORDER BY id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                sale.Payments.Add(new SalePayment
                {
                    Method = reader.GetString(reader.GetOrdinal("method")),
                    Amount = reader.GetInt64(reader.GetOrdinal("amount")),
                    Detail = reader.GetString(reader.GetOrdinal("detail"))
                });
            }
        }

        // Cetak ulang struk kasbon: saldo utang member tepat setelah transaksi ini.
        if (sale.MemberId.HasValue && sale.Payments.Any(p => p.Method == "Kasbon"))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT COALESCE(SUM(amount),0) FROM member_credit_entries
                WHERE member_id=$member AND id <= (SELECT MIN(id) FROM member_credit_entries WHERE sale_id=$id AND kind='Kasbon')
                """;
            cmd.AddParam("$member", sale.MemberId.Value); cmd.AddParam("$id", id);
            sale.CreditBalanceAfter = Convert.ToInt64(cmd.ExecuteScalar());
        }

        return sale;
    }
}
