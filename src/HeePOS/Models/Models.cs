namespace HeePOS.Models;

public sealed class Product
{
    public ProductUnit? SaleUnit { get; set; }
    public long Id { get; set; }
    public string Barcode { get; set; } = "";
    public string ScalePlu { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Unit { get; set; } = "pcs";
    public long CostPrice { get; set; }
    public long SellPrice { get; set; }
    public long Stock { get; set; }
    public long MinStock { get; set; }
    public bool TrackExpiry { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public bool IsLowStock => !IsStockless && Stock <= MinStock;
    public string StockLabel => IsStockless ? "Jasa" : $"{Stock:N0} {Unit}";
    /// <summary>Tampil sebagai tombol cepat di Kasir.</summary>
    public bool IsFavorite { get; set; }
    /// <summary>Jasa atau barang tanpa persediaan: stok tidak dihitung.</summary>
    public bool IsStockless { get; set; }
    public Product Clone() => (Product)MemberwiseClone();
}

public sealed class CategoryInfo
{
    public string Name { get; set; } = "";
    public int ProductCount { get; set; }
    public string UsageLabel => ProductCount == 0 ? "Belum dipakai" : $"{ProductCount} produk";
}

public sealed class ProductBatch
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public DateTime? ExpiryDate { get; set; }
    public string ExpiryLabel => ExpiryDate?.ToString("dd/MM/yyyy") ?? "Belum diketahui";
    public long QtyRemaining { get; set; }
    public long UnitCost { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class StockMovement
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Barcode { get; set; } = "";
    public long QtyDelta { get; set; }
    public string Type { get; set; } = "";
    public string Reference { get; set; } = "";
    public long UnitCost { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class Sale
{
    public string OperatorName { get; set; } = "";
    public long? HeldCartId { get; set; }
    public long HeldCartRevision { get; set; }
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long Subtotal { get; set; }
    public long ItemDiscountTotal { get; set; }
    public long TransactionDiscount { get; set; }
    public long MemberDiscount { get; set; }
    /// <summary>Diskon tier member berdasarkan total belanja.</summary>
    public long TierDiscount { get; set; }
    public long PromoDiscount { get; set; }
    public string PromoLabel { get; set; } = "";
    public string VoucherCode { get; set; } = "";
    public long VoucherDiscount { get; set; }
    public string GiftCardCode { get; set; } = "";
    public long GiftCardAmount { get; set; }
    public string SyncUuid { get; set; } = "";
    public long? OutletId { get; set; }
    public string OutletName { get; set; } = "";
    /// <summary>Transaksi hasil sinkronisasi LAN: nomor dan waktu asal dipertahankan.</summary>
    public bool FromSync { get; set; }
    /// <summary>Potongan pembulatan tunai; Total sudah dikurangi nilai ini.</summary>
    public long Rounding { get; set; }
    public string DiscountLabel { get; set; } = "";
    public decimal TaxRate { get; set; }
    public bool TaxIncluded { get; set; }
    public long TaxAmount { get; set; }
    public long Total { get; set; }
    public long PaidAmount { get; set; }
    public long ChangeAmount { get; set; }
    public string PaymentMethod { get; set; } = "Tunai";
    public string PaymentDetail { get; set; } = "";
    public long? MemberId { get; set; }
    public string MemberName { get; set; } = "";
    public Services.LoyaltyRules? LoyaltyPolicy { get; set; }
    public long PointsEarned { get; set; }
    public long PointsRedeemed { get; set; }
    /// <summary>Saldo utang kasbon member setelah transaksi ini; hanya terisi untuk transaksi baru berkasbon (tidak disimpan).</summary>
    public long? CreditBalanceAfter { get; set; }
    public long? ShiftId { get; set; }
    public long CostTotal { get; set; }
    public string Status { get; set; } = "Completed";
    public string Note { get; set; } = "";
    public List<SaleItem> Items { get; set; } = new();
    public List<SalePayment> Payments { get; set; } = new();

    public long GrossProfit => Items.Sum(i => i.Profit);
    public bool IsVoided => Status == "Voided";
    public bool IsSplitPayment => Payments.Count > 1 || PaymentMethod == "Campuran";
    public string PaymentLabel => IsSplitPayment ? "Campuran" : PaymentMethod;
}

public sealed class SalePayment
{
    public string Method { get; set; } = "Tunai";
    public long Amount { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class SaleItem
{
    public long? UnitId { get; set; }
    public string UnitName { get; set; } = "";
    public long UnitFactor { get; set; } = 1;
    /// <summary>Jasa/tanpa stok saat dijual: retur dan pembatalan tidak mengembalikan persediaan.</summary>
    public bool IsStockless { get; set; }
    public long BaseQty => checked(Qty * UnitFactor);
    public long Id { get; set; }
    public long SaleId { get; set; }
    public long ProductId { get; set; }
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long UnitPrice { get; set; }
    public long UnitCost { get; set; }
    public long DiscountAmount { get; set; }
    public long LineTotal { get; set; }
    public long ReturnedQty { get; set; }
    public long RefundedAmount { get; set; }
    /// <summary>Price comes from a scale barcode (not persisted); validated against the product PLU.</summary>
    public bool IsScalePrice { get; set; }

    public long Profit => LineTotal - (UnitCost * Qty);
    public long ReturnableQty => Math.Max(0, Qty - ReturnedQty);
}

public sealed class SaleReturn
{
    public long Id { get; set; }
    public long SaleId { get; set; }
    public string SaleNumber { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long RefundAmount { get; set; }
    public long CashRefund { get; set; }
    public long NonCashRefund => RefundAmount - CashRefund;
    public bool Restocked { get; set; }
    public string Note { get; set; } = "";
    public List<SaleReturnItem> Items { get; set; } = new();
}

public sealed class SaleReturnItem
{
    public long SaleItemId { get; set; }
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long Amount { get; set; }
}

public sealed class PaymentAccount
{
    public string Bank { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string DisplayName => $"{Bank} {AccountNumber} a.n. {AccountName}";
}

public sealed class DailyPoint
{
    public DateTime Date { get; set; }
    public int Transactions { get; set; }
    public long Total { get; set; }
    public long Profit { get; set; }
}

public sealed class TopProduct
{
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long Revenue { get; set; }
}

public sealed class PaymentBreakdown
{
    public string Method { get; set; } = "";
    public int Transactions { get; set; }
    public long Total { get; set; }
}

public sealed class ReportSummary
{
    public int Transactions { get; set; }
    public long GrossSales { get; set; }
    public long Discounts { get; set; }
    public long Tax { get; set; }
    public long NetSales { get; set; }
    public long Cost { get; set; }
    public long Profit { get; set; }
    public long Returns { get; set; }
    public long Refunds { get; set; }
    public long AverageBasket => Transactions == 0 ? 0 : NetSales / Transactions;
}

public sealed class Supplier
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string Note { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(Phone) ? Name : $"{Name} · {Phone}";
}

public sealed class PurchaseOrder
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public DateTime OrderDate { get; set; }
    public DateTime? ExpectedDate { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string Note { get; set; } = "";
    public long Total { get; set; }
    public List<PurchaseOrderItem> Items { get; set; } = new();

    public string StatusLabel => Status switch
    {
        "Draft" => "Draf",
        "Ordered" => "Dipesan",
        "PartiallyReceived" => "Diterima sebagian",
        "Received" => "Diterima",
        "Cancelled" => "Dibatalkan",
        _ => Status
    };

    public bool CanReceive => Status is "Draft" or "Ordered" or "PartiallyReceived";
}

public sealed class PurchaseOrderItem
{
    public long? UnitId { get; set; }
    public string UnitName { get; set; } = "";
    public long UnitFactor { get; set; } = 1;
    public long Id { get; set; }
    public long PurchaseOrderId { get; set; }
    public long ProductId { get; set; }
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long UnitCost { get; set; }
    public long ReceivedQty { get; set; }
    public long LineTotal { get; set; }
    public long RemainingQty => Math.Max(0, Qty - ReceivedQty);
}

public sealed class StockOpname
{
    public long Revision { get; set; }
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<StockOpnameItem> Items { get; set; } = new();

    public string StatusLabel => Status == "Completed" ? "Selesai" : "Draf";
    public long TotalDifference { get; set; }
    public int ItemCount { get; set; }
}

public sealed record ProductPriceHistory(long Id, DateTime ChangedAt, long? OldCost,
    long NewCost, long? OldSell, long NewSell, string Kind)
{
    public string KindLabel => Kind switch { "Baseline" => "Saldo awal migrasi", "Created" => "Produk baru", _ => "Perubahan harga" };
    public string OldCostLabel => OldCost.HasValue ? Services.Money.Format(OldCost.Value) : "—";
    public string OldSellLabel => OldSell.HasValue ? Services.Money.Format(OldSell.Value) : "—";
    public string NewCostLabel => Services.Money.Format(NewCost);
    public string NewSellLabel => Services.Money.Format(NewSell);
}

public sealed class StockOpnameItem
{
    public long Id { get; set; }
    public long StockOpnameId { get; set; }
    public long ProductId { get; set; }
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long SystemStock { get; set; }
    public long PhysicalStock { get; set; }
    public long Difference { get; set; }
}

public sealed class Member
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public long Points { get; set; }
    public long TotalSpend { get; set; }
    public bool IsActive { get; set; } = true;
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Batas kasbon (rupiah). 0 berarti kasbon tidak diizinkan.</summary>
    public long CreditLimit { get; set; }
    /// <summary>Saldo kasbon (positif = member berutang, negatif = kelebihan bayar).</summary>
    public long CreditBalance { get; set; }
    public long CreditAvailable => Math.Max(0, CreditLimit - Math.Max(0, CreditBalance));

    public string DisplayName => string.IsNullOrWhiteSpace(Phone) ? Name : $"{Name} · {Phone}";
    public string PointsLabel => $"{Points:N0} poin";
}

public sealed class CashShift
{
    public long Id { get; set; }
    public DateTime OpenedAt { get; set; }
    public string OpenedBy { get; set; } = "Pemilik";
    public long OpeningCash { get; set; }
    public DateTime? ClosedAt { get; set; }
    public long? ClosingCash { get; set; }
    public long? ExpectedCash { get; set; }
    public long? Difference { get; set; }
    public string Note { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string ClosedBy { get; set; } = "";
    public string HandoverFrom { get; set; } = "";
    public string HandoverTo { get; set; } = "";
    public DateTime? HandoverAt { get; set; }
    public string HandoverNote { get; set; } = "";

    public bool IsOpen => Status == "Open";
    public string StatusLabel => IsOpen ? "Buka" : "Tutup";
}

public sealed class CashMovement
{
    public long Id { get; set; }
    public long ShiftId { get; set; }
    public string Type { get; set; } = "";
    public long Amount { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string TypeLabel => Type switch
    {
        "in" => "Kas Masuk",
        "out" => "Kas Keluar",
        "sale" => "Penjualan Tunai",
        "refund" => "Refund Tunai",
        "supplier-payment" => "Bayar Pemasok",
        "supplier-refund" => "Refund Pemasok",
        "operating-expense" => "Biaya Operasional",
        "expense-cancel" => "Pembatalan Biaya",
        "credit-payment" => "Pembayaran Kasbon",
        _ => Type
    };
}

public sealed record PurchaseReceiptLine(long ItemId, long Qty, DateTime? ExpiryDate = null);

public sealed record CashShiftReport(CashShift Shift, DateTime CapturedAt,
    IReadOnlyList<CashMovement> Movements)
{
    public bool IsFinal => !Shift.IsOpen;
    public long NetMovement => Movements.Aggregate(0L, (total, item) => checked(total + item.Amount));
    public long ExpectedCash => IsFinal ? Shift.ExpectedCash
        ?? throw new InvalidOperationException("Saldo penutupan shift tidak tersedia.")
        : checked(Shift.OpeningCash + NetMovement);
}

public sealed record MemberPointEntry(long Id, DateTime CreatedAt, long Earned, long Redeemed,
    long Balance, string Kind, string Reference);
