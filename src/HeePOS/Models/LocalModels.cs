namespace HeePOS.Models;

public sealed class Voucher
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "nominal"; // nominal | percent
    public long Value { get; set; }
    public long MinPurchase { get; set; }
    public long MaxDiscount { get; set; }
    public DateTime StartsAt { get; set; } = DateTime.Today;
    public DateTime EndsAt { get; set; } = DateTime.Today.AddMonths(1);
    public bool Active { get; set; } = true;
    public long UsageLimit { get; set; }
    public long UsedCount { get; set; }
    public bool MemberOnly { get; set; }
    public string SyncUuid { get; set; } = "";
    public string Label => $"{Code} - {Name} ({(Kind == "percent" ? $"{Value}%" : Services.Money.Format(Value))}" +
        (MinPurchase > 0 ? $", min {Services.Money.Format(MinPurchase)}" : "") +
        (UsedCount > 0 || UsageLimit > 0 ? $", dipakai {UsedCount}/{ (UsageLimit == 0 ? "∞" : UsageLimit.ToString())}" : "") +
        (Active ? "" : ", nonaktif") + ")";
}

public sealed class GiftCard
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public long InitialBalance { get; set; }
    public long Balance { get; set; }
    public bool Active { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }
    public string SyncUuid { get; set; } = "";
    public string Label => $"{Code} - saldo {Services.Money.Format(Balance)}" +
        (ExpiresAt.HasValue ? $", kedaluwarsa {ExpiresAt:dd/MM/yyyy}" : "") + (Active ? "" : ", nonaktif");
}

public sealed class GiftCardTransaction
{
    public long Id { get; set; }
    public long GiftCardId { get; set; }
    public long? SaleId { get; set; }
    public long Amount { get; set; }
    public string Kind { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class BundlePromo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long BuyProductId { get; set; }
    public string BuyProductName { get; set; } = "";
    public long BuyQty { get; set; } = 1;
    public long FreeProductId { get; set; }
    public string FreeProductName { get; set; } = "";
    public long FreeQty { get; set; } = 1;
    public int DiscountPercent { get; set; } = 100;
    public DateTime StartsAt { get; set; } = DateTime.Today;
    public DateTime EndsAt { get; set; } = DateTime.Today.AddMonths(1);
    public bool Active { get; set; } = true;
    public string Label => $"{Name}: beli {BuyQty:N0} {BuyProductName} gratis/diskon {DiscountPercent}% {FreeQty:N0} {FreeProductName}" +
        $" ({StartsAt:dd/MM/yyyy}-{EndsAt:dd/MM/yyyy})" + (Active ? "" : " (nonaktif)");
}

public sealed record PromoLine(long ProductId, long Qty, long UnitPrice);

public sealed record PromoCalculation(long Discount, string Label);

public sealed class LocationValuation
{
    public long LocationId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "outlet";
    public bool IsDefault { get; set; }
    public int ProductCount { get; set; }
    public long TotalQty { get; set; }
    public long TotalValue { get; set; }
    public int LowStockCount { get; set; }
    public long NetTransferQty { get; set; }
    public long VarianceQty { get; set; }
    public string Label => $"{Name} ({Code}, {(Kind == "gudang" ? "gudang" : "outlet")})" + (IsDefault ? " [utama]" : "") +
        $": {ProductCount} produk, {TotalQty:N0} unit, nilai {Services.Money.Format(TotalValue)}, menipis {LowStockCount}" +
        $", transfer bersih {NetTransferQty:N0}, selisih {VarianceQty:N0}";
}

public sealed class MemberTier
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long MinSpend { get; set; }
    public int DiscountPercent { get; set; }
    public int PointMultiplier { get; set; } = 10;
    public DateTime CreatedAt { get; set; }
    public string Label => $"{Name} (≥ {Services.Money.Format(MinSpend)}, diskon {DiscountPercent}%, poin ×{PointMultiplier / 10m:0.##})";
}

public sealed class StockLocation
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "outlet";
    public bool IsDefault { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public string KindLabel => Kind == "gudang" ? "Gudang" : "Outlet";
    public string Label => $"{Name} ({Code}, {KindLabel})" + (IsDefault ? " - utama" : "") + (Active ? "" : " - nonaktif");
}

public sealed class ProductStock
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Barcode { get; set; } = "";
    public string Unit { get; set; } = "";
    public long LocationId { get; set; }
    public string LocationName { get; set; } = "";
    public string LocationCode { get; set; } = "";
    public long Stock { get; set; }
    public long MinStock { get; set; }
    public DateTime UpdatedAt { get; set; }
    public bool IsLow => Stock <= MinStock;
    public string Label => $"{LocationName}: {Stock:N0} {Unit}" + (IsLow ? " (menipis)" : "");
}

public sealed class StockTransfer
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public long ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public long FromLocationId { get; set; }
    public string FromLocationName { get; set; } = "";
    public long ToLocationId { get; set; }
    public string ToLocationName { get; set; } = "";
    public long Qty { get; set; }
    public long UnitCost { get; set; }
    public string Note { get; set; } = "";
    public string OperatorName { get; set; } = "";
    public string SyncUuid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string Label => $"{Number}: {ProductName} {Qty:N0} {Unit} — {FromLocationName} → {ToLocationName}";
}

public sealed class SupplierProduct
{
    public long ProductId { get; set; }
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public string SupplierSku { get; set; } = "";
    public long LastCost { get; set; }
    public long LatestPoCost { get; set; }
    public DateTime? LatestPoDate { get; set; }
    public int LeadDays { get; set; }
    public bool Preferred { get; set; }
    public string Note { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public long EffectiveCost => LastCost > 0 ? LastCost : LatestPoCost;
    public string Label => $"{SupplierName} — {Services.Money.Format(EffectiveCost)}" +
        (LatestPoDate.HasValue ? $" (PO terakhir {LatestPoDate:dd/MM/yyyy})" : "") +
        (LeadDays > 0 ? $", {LeadDays} hari" : "") + (Preferred ? ", utama" : "");
}

public sealed class MarkdownRule
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int DaysBefore { get; set; } = 1;
    public int DiscountPercent { get; set; } = 10;
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public string Label => $"{Name}: H-{DaysBefore} diskon {DiscountPercent}%" + (Active ? "" : " (nonaktif)");
}

public sealed class ExpiringBatchAlert
{
    public long BatchId { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public DateTime? ExpiryDate { get; set; }
    public long QtyRemaining { get; set; }
    public long UnitCost { get; set; }
    public long RegularPrice { get; set; }
    public long SuggestedPrice { get; set; }
    public int DiscountPercent { get; set; }
    public int? DaysLeft => ExpiryDate.HasValue ? (ExpiryDate.Value.Date - DateTime.Today).Days : null;
    public string Label => $"{ProductName}: {QtyRemaining:N0} {Unit}, kedaluwarsa {ExpiryDate:dd/MM/yyyy} " +
        $"({(DaysLeft is int d ? (d < 0 ? $"lewat {-d} hari" : $"H-{d}") : "tanpa tanggal")})" +
        (DiscountPercent > 0 ? $", markdown {DiscountPercent}% → {Services.Money.Format(SuggestedPrice)}" : "");
}

public sealed class CashDenomination
{
    public long Id { get; set; }
    public long Value { get; set; }
    public string Kind { get; set; } = "note";
    public string Label { get; set; } = "";
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class CashCount
{
    public long Id { get; set; }
    public long ShiftId { get; set; }
    public string Kind { get; set; } = "close";
    public Dictionary<long, long> Denominations { get; set; } = new();
    public long Total { get; set; }
    public long? Expected { get; set; }
    public long? Difference { get; set; }
    public bool Blind { get; set; }
    public string CountedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class OperatorCashSummary
{
    public string OperatorName { get; set; } = "";
    public int Shifts { get; set; }
    public long TotalDifference { get; set; }
    public long TotalSales { get; set; }
    public long CashSales { get; set; }
    public int ShortShifts { get; set; }
    public int OverShifts { get; set; }
}

public sealed class Outlet
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public bool IsDefault { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public string DbPath { get; set; } = "";
    public bool HasSeparateDatabase => !string.IsNullOrWhiteSpace(DbPath);
    public string Label => $"{Name} ({Code})" + (IsDefault ? " - pusat" : "") +
        (HasSeparateDatabase ? " - DB terpisah" : "") + (Active ? "" : " - nonaktif");
}

public sealed class OutletReportRow
{
    public long OutletId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int Transactions { get; set; }
    public long NetSales { get; set; }
    public long Profit { get; set; }
    public long CashSales { get; set; }
    public long Expenses { get; set; }
    public long OpenShiftCash { get; set; }
    public string Error { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public string Label => $"{Name} ({Code}): {Transactions} transaksi, omzet {Services.Money.Format(NetSales)}, laba kotor {Services.Money.Format(Profit)}, tunai {Services.Money.Format(CashSales)}, biaya {Services.Money.Format(Expenses)}, kas shift terbuka {Services.Money.Format(OpenShiftCash)}" +
        (HasError ? $" | GAGAL: {Error}" : "");
}

public sealed class OutletReportResult
{
    public List<OutletReportRow> Rows { get; init; } = new();
    public int Transactions => Rows.Sum(r => r.Transactions);
    public long NetSales => Rows.Sum(r => r.NetSales);
    public long Profit => Rows.Sum(r => r.Profit);
    public long CashSales => Rows.Sum(r => r.CashSales);
    public long Expenses => Rows.Sum(r => r.Expenses);
    public long OpenShiftCash => Rows.Sum(r => r.OpenShiftCash);
    public int ErrorCount => Rows.Count(r => r.HasError);
    public bool HasErrors => ErrorCount > 0;
}

public sealed class SyncConflict
{
    public long Id { get; set; }
    public string Entity { get; set; } = "";
    public string EntityUuid { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string Resolution { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsResolved => ResolvedAt.HasValue;
    public string Label => $"{CreatedAt:dd/MM/yyyy HH:mm} | {Entity} {EntityUuid} | perangkat {DeviceId} | {Resolution} | {Detail}" +
        (IsResolved ? $" | selesai {ResolvedAt:dd/MM HH:mm}" : " | BELUM SELESAI");
}

public sealed class SyncOutboxEntry
{
    public long Seq { get; set; }
    public string OperationUuid { get; set; } = "";
    public string Entity { get; set; } = "";
    public string EntityUuid { get; set; } = "";
    public string Operation { get; set; } = "upsert";
    public string Payload { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int Attempts { get; set; }
    public string LastError { get; set; } = "";
}

public sealed class SyncChange
{
    public long Seq { get; set; }
    public string Entity { get; set; } = "";
    public string EntityUuid { get; set; } = "";
    public string Operation { get; set; } = "upsert";
    public string Payload { get; set; } = "{}";
    public string DeviceId { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class SyncDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "terminal";
    public DateTime? LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool Active { get; set; } = true;
    public string Label => $"{Name} ({Role}) - {(LastSeenAt.HasValue ? LastSeenAt.Value.ToString("dd/MM HH:mm") : "belum sinkron")}";
}

public sealed class SyncDeviceRegistration
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "standalone";
    public DateTime CreatedAt { get; set; }
}

public sealed class SyncPackageSummary
{
    public int Products { get; set; }
    public int Members { get; set; }
    public int Suppliers { get; set; }
    public int Vouchers { get; set; }
    public int GiftCards { get; set; }
    public int Sales { get; set; }
    public DateTime CreatedAt { get; set; }
    public string DeviceId { get; set; } = "";
}
