using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class SaleRepository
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
            if (rules != sale.LoyaltyPolicy || sale.PointsEarned != rules.Earn(sale.Total) ||
                sale.MemberDiscount != rules.Discount(sale.PointsRedeemed))
                throw new InvalidOperationException("Aturan poin berubah. Muat ulang kasir dan periksa kembali penukaran poin.");
        }
        sale.OperatorName = OperatorSession.Current?.Name ?? "Pemilik lokal";
        sale.CreatedAt = DateTime.Now;
        sale.Number = NextNumber(conn, tx, sale.CreatedAt);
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
            if (product.Stock < item.BaseQty)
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

            batchAllocations[item] = StockBatchLedger.Take(conn, tx, item.ProductId, item.BaseQty);

            ProductRepository.InsertMovement(conn, item.ProductId, -item.BaseQty, "sale", sale.Number,
                product.CostPrice, "", tx);
        }

        sale.PaymentDetail = string.Join(" + ", sale.Payments.Select(p => $"{p.Method} {p.Amount:N0} {p.Detail}"));

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO sales(number, created_at, subtotal, item_discount_total, transaction_discount,
                    member_discount, discount_label, tax_rate, tax_included, tax_amount, total,
                    paid_amount, change_amount, payment_method, payment_detail, cost_total, status,
                    note, member_id, member_name, points_earned, points_redeemed, shift_id, operator_id, operator_name, rounding)
                VALUES($number, $created, $subtotal, $itemDiscount, $trxDiscount, $memberDiscount,
                    $discountLabel, $taxRate, $taxIncluded, $taxAmount, $total, $paid, $change,
                    $method, $detail, $cost, 'Completed', $note, $member, $memberName,
                    $pointsEarned, $pointsRedeemed, $shift, $operatorId, $operatorName, $rounding)
                """;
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

        AuditLog.Write(conn, tx, "sale.void", $"{sale.Number}, total {sale.Total:N0}, alasan: {reason}");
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
        var saleReturn = new SaleReturn
        {
            SaleId = saleId,
            SaleNumber = sale.Number,
            CreatedAt = DateTime.Now,
            RefundAmount = refund,
            CashRefund = Math.Min(netCash, previousRefund + refund) - Math.Min(netCash, previousRefund),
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
        if (returnShift.HasValue && refund > 0)
        {
            if (saleReturn.CashRefund > 0)
                CashDrawerRepository.AddMovement(conn, tx, returnShift.Value, "refund",
                    -saleReturn.CashRefund, "Retur " + sale.Number, Db.Iso(DateTime.Now));
        }

        AuditLog.Write(conn, tx, "sale.return", $"{sale.Number}, refund {refund:N0}, " +
            (restock ? "barang kembali ke stok" : "barang tidak kembali ke stok"));
        tx.Commit();
        AppLog.Info("sale", $"return number={sale.Number} refund={saleReturn.RefundAmount} cash={saleReturn.CashRefund} restock={restock} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");

        return saleReturn;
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
        Rounding = r.GetInt64(r.GetOrdinal("rounding"))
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
