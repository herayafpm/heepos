using HeePOS.Models;

namespace HeePOS.Services;

public sealed class LanRequest
{
    public string Type { get; set; } = "";
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    public string IssuedAtUtc { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string OutletCode { get; set; } = "";
    public string OutletSecret { get; set; } = "";
    public string ReservationId { get; set; } = "";
    public string GiftCardCode { get; set; } = "";
    public long GiftCardAmount { get; set; }
    public string Token { get; set; } = "";
    public long SinceSeq { get; set; }
    public List<LanSaleDto> Sales { get; set; } = new();
    public List<LanSaleAdjustmentDto> SaleAdjustments { get; set; } = new();
    public List<LanShiftDto> Shifts { get; set; } = new();
    public List<LanProductDto> Products { get; set; } = new();
    public List<LanTransferDto> Transfers { get; set; } = new();
    public List<LanMemberDto> Members { get; set; } = new();
    public List<LanVoucherDto> Vouchers { get; set; } = new();
    public List<LanGiftCardDto> GiftCards { get; set; } = new();
    public List<LanPurchaseOrderDto> PurchaseOrders { get; set; } = new();
    public List<LanSupplierInvoiceDto> SupplierInvoices { get; set; } = new();
    public List<LanSupplierPaymentDto> SupplierPayments { get; set; } = new();
    public List<LanSupplierReturnDto> SupplierReturns { get; set; } = new();
    public List<LanSupplierRefundDto> SupplierRefunds { get; set; } = new();
}

public sealed class LanResponse
{
    public string RequestId { get; set; } = "";
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public long GiftCardBalance { get; set; }
    public string Token { get; set; } = "";
    public string HostDeviceId { get; set; } = "";
    public string HostName { get; set; } = "";
    public long LastSeq { get; set; }
    public List<LanChangeDto> Changes { get; set; } = new();
    public LanCatalogDto? Catalog { get; set; }
    public List<string> AcceptedSaleUuids { get; set; } = new();
    public List<string> AcceptedSaleAdjustmentUuids { get; set; } = new();
    public List<string> AcceptedShiftUuids { get; set; } = new();
    public List<string> AcceptedProductUuids { get; set; } = new();
    public List<string> AcceptedTransferUuids { get; set; } = new();
    public List<string> AcceptedMemberUuids { get; set; } = new();
    public List<string> AcceptedVoucherUuids { get; set; } = new();
    public List<string> AcceptedGiftCardUuids { get; set; } = new();
    public List<string> AcceptedGiftCardOperationIds { get; set; } = new();
    public List<string> AcceptedPurchaseOrderUuids { get; set; } = new();
    public List<string> AcceptedSupplierInvoiceUuids { get; set; } = new();
    public List<string> AcceptedSupplierPaymentUuids { get; set; } = new();
    public List<string> AcceptedSupplierReturnUuids { get; set; } = new();
    public List<string> AcceptedSupplierRefundUuids { get; set; } = new();
}

public sealed class LanSupplierReturnDto
{
    public string SyncUuid { get; set; } = "";
    public string Number { get; set; } = "";
    public string InvoiceSyncUuid { get; set; } = "";
    public string InvoiceNumber { get; set; } = "";
    public long Total { get; set; }
    public long RefundAmount { get; set; }
    public string RefundMethod { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanSupplierRefundDto
{
    public string SyncUuid { get; set; } = "";
    public string InvoiceSyncUuid { get; set; } = "";
    public string InvoiceNumber { get; set; } = "";
    public long Amount { get; set; }
    public string Method { get; set; } = "Transfer";
    public string Reference { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanSupplierInvoiceDto
{
    public string SyncUuid { get; set; } = "";
    public string Number { get; set; } = "";
    public string SupplierName { get; set; } = "";
    public string SupplierPhone { get; set; } = "";
    public string SupplierAddress { get; set; } = "";
    public string PurchaseOrderNumber { get; set; } = "";
    public string SupplierReference { get; set; } = "";
    public DateTime InvoiceDate { get; set; }
    public DateTime DueDate { get; set; }
    public long Total { get; set; }
    public string Note { get; set; } = "";
    public string OutletCode { get; set; } = "";
}

public sealed class LanSupplierPaymentDto
{
    public string SyncUuid { get; set; } = "";
    public string InvoiceSyncUuid { get; set; } = "";
    public string InvoiceNumber { get; set; } = "";
    public long Amount { get; set; }
    public string Method { get; set; } = "Transfer";
    public string Reference { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanChangeDto
{
    public long Seq { get; set; }
    public string Entity { get; set; } = "";
    public string EntityUuid { get; set; } = "";
    public string Operation { get; set; } = "upsert";
    public string Payload { get; set; } = "{}";
    public string DeviceId { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanCatalogDto
{
    public List<LanProductDto> Products { get; set; } = new();
    public List<LanMemberDto> Members { get; set; } = new();
    public List<LanVoucherDto> Vouchers { get; set; } = new();
    public List<LanGiftCardDto> GiftCards { get; set; } = new();
    public List<LanLocationDto> Locations { get; set; } = new();
    public List<LanOutletDto> Outlets { get; set; } = new();
}

public sealed class LanOutletDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public bool IsDefault { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class LanProductDto
{
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Unit { get; set; } = "pcs";
    public string ScalePlu { get; set; } = "";
    public long CostPrice { get; set; }
    public long SellPrice { get; set; }
    public long Stock { get; set; }
    public long MinStock { get; set; }
    public bool TrackExpiry { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsFavorite { get; set; }
    public bool IsStockless { get; set; }
    public string UpdatedAt { get; set; } = "";
    public string SyncUuid { get; set; } = "";
    public List<LanUnitDto> Units { get; set; } = new();
}

public sealed class LanUnitDto
{
    public string Name { get; set; } = "";
    public string Barcode { get; set; } = "";
    public long Factor { get; set; } = 1;
    public long SellPrice { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class LanMemberDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public string Note { get; set; } = "";
    public long Points { get; set; }
    public long TotalSpend { get; set; }
    public long CreditLimit { get; set; }
    public long CreditBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string UpdatedAt { get; set; } = "";
    public string SyncUuid { get; set; } = "";
}

public sealed class LanVoucherDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "nominal";
    public long Value { get; set; }
    public long MinPurchase { get; set; }
    public long MaxDiscount { get; set; }
    public string StartsAt { get; set; } = "";
    public string EndsAt { get; set; } = "";
    public bool Active { get; set; }
    public long UsageLimit { get; set; }
    public long UsedCount { get; set; }
    public bool MemberOnly { get; set; }
    public string UpdatedAt { get; set; } = "";
    public string SyncUuid { get; set; } = "";
}

public sealed class LanGiftCardDto
{
    public string Code { get; set; } = "";
    public long Balance { get; set; }
    public long InitialBalance { get; set; }
    public bool Active { get; set; }
    public string? ExpiresAt { get; set; }
    public string UpdatedAt { get; set; } = "";
    public string SyncUuid { get; set; } = "";
    /// <summary>UUID operasi outbox untuk operasi delta idempoten; kosong untuk snapshot lama.</summary>
    public string OperationId { get; set; } = "";
    /// <summary>create, topup, adjust, atau set_active.</summary>
    public string OperationKind { get; set; } = "";
    public long OperationDelta { get; set; }
}

public sealed class LanGiftCardOperation
{
    public long GiftCardId { get; set; }
    public string Kind { get; set; } = "";
    public long Delta { get; set; }
}

public sealed class LanLocationDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
    public string Kind { get; set; } = "outlet";
}

public sealed class LanSaleDto
{
    public string SyncUuid { get; set; } = "";
    public string Number { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long Subtotal { get; set; }
    public long ItemDiscountTotal { get; set; }
    public long TransactionDiscount { get; set; }
    public long MemberDiscount { get; set; }
    public long TierDiscount { get; set; }
    public long PromoDiscount { get; set; }
    public string PromoLabel { get; set; } = "";
    public string ShiftSyncUuid { get; set; } = "";
    public string OutletCode { get; set; } = "";
    public string VoucherCode { get; set; } = "";
    public long VoucherDiscount { get; set; }
    public string GiftCardCode { get; set; } = "";
    public long GiftCardAmount { get; set; }
    public string GiftCardReservationId { get; set; } = "";
    public string DiscountLabel { get; set; } = "";
    public string TaxRate { get; set; } = "0";
    public bool TaxIncluded { get; set; }
    public long TaxAmount { get; set; }
    public long Total { get; set; }
    public long PaidAmount { get; set; }
    public long ChangeAmount { get; set; }
    public string PaymentMethod { get; set; } = "Tunai";
    public string PaymentDetail { get; set; } = "";
    public long CostTotal { get; set; }
    public string Note { get; set; } = "";
    public string MemberCode { get; set; } = "";
    public string MemberName { get; set; } = "";
    public long PointsEarned { get; set; }
    public long PointsRedeemed { get; set; }
    public long Rounding { get; set; }
    public string OperatorName { get; set; } = "";
    public List<LanSaleItemDto> Items { get; set; } = new();
    public List<LanPaymentDto> Payments { get; set; } = new();

    public static LanSaleDto FromSale(Sale sale, string memberCode) => new()
    {
        SyncUuid = sale.SyncUuid, Number = sale.Number, CreatedAt = sale.CreatedAt,
        Subtotal = sale.Subtotal, ItemDiscountTotal = sale.ItemDiscountTotal,
        TransactionDiscount = sale.TransactionDiscount, MemberDiscount = sale.MemberDiscount,
        TierDiscount = sale.TierDiscount, PromoDiscount = sale.PromoDiscount, PromoLabel = sale.PromoLabel,
        VoucherCode = sale.VoucherCode, VoucherDiscount = sale.VoucherDiscount,
        GiftCardCode = sale.GiftCardCode, GiftCardAmount = sale.GiftCardAmount,
        DiscountLabel = sale.DiscountLabel, TaxRate = sale.TaxRate.ToString(System.Globalization.CultureInfo.InvariantCulture),
        TaxIncluded = sale.TaxIncluded, TaxAmount = sale.TaxAmount, Total = sale.Total,
        PaidAmount = sale.PaidAmount, ChangeAmount = sale.ChangeAmount, PaymentMethod = sale.PaymentMethod,
        PaymentDetail = sale.PaymentDetail, CostTotal = sale.CostTotal, Note = sale.Note,
        MemberCode = memberCode, MemberName = sale.MemberName, PointsEarned = sale.PointsEarned,
        PointsRedeemed = sale.PointsRedeemed, Rounding = sale.Rounding,
        OperatorName = sale.OperatorName,
        Items = sale.Items.Select(i => new LanSaleItemDto
        {
            Barcode = i.Barcode, Name = i.Name, Qty = i.Qty, UnitPrice = i.UnitPrice,
            UnitCost = i.UnitCost, DiscountAmount = i.DiscountAmount, LineTotal = i.LineTotal,
            UnitName = i.UnitName, UnitFactor = i.UnitFactor, IsStockless = i.IsStockless
        }).ToList(),
        Payments = sale.Payments.Select(p => new LanPaymentDto
        {
            Method = p.Method, Amount = p.Amount, Detail = p.Detail
        }).ToList()
    };
}

public sealed class LanSaleItemDto
{
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long UnitPrice { get; set; }
    public long UnitCost { get; set; }
    public long DiscountAmount { get; set; }
    public long LineTotal { get; set; }
    public string UnitName { get; set; } = "";
    public long UnitFactor { get; set; } = 1;
    public bool IsStockless { get; set; }
}

public sealed class LanSaleAdjustmentDto
{
    public string OperationId { get; set; } = "";
    public string SaleSyncUuid { get; set; } = "";
    public string Kind { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long RefundAmount { get; set; }
    public bool Restocked { get; set; }
    public string Note { get; set; } = "";
    public List<LanSaleAdjustmentItemDto> Items { get; set; } = new();
}

public sealed class LanSaleAdjustmentItemDto
{
    public int ItemIndex { get; set; }
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long UnitFactor { get; set; } = 1;
    public long Amount { get; set; }
}

public sealed class LanPaymentDto
{
    public string Method { get; set; } = "Tunai";
    public long Amount { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class LanShiftDto
{
    public string SyncUuid { get; set; } = "";
    public DateTime OpenedAt { get; set; }
    public string OpenedBy { get; set; } = "";
    public long OpeningCash { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string ClosedBy { get; set; } = "";
    public long? ClosingCash { get; set; }
    public long? ExpectedCash { get; set; }
    public long? Difference { get; set; }
    public string Note { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string HandoverFrom { get; set; } = "";
    public string HandoverTo { get; set; } = "";
    public DateTime? HandoverAt { get; set; }
    public string HandoverNote { get; set; } = "";
    public List<LanShiftMovementDto> Movements { get; set; } = new();
    public List<LanShiftCountDto> Counts { get; set; } = new();
}

public sealed class LanShiftMovementDto
{
    public string Type { get; set; } = "";
    public long Amount { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanShiftCountDto
{
    public string Kind { get; set; } = "close";
    public string DenominationsJson { get; set; } = "{}";
    public long Total { get; set; }
    public long? Expected { get; set; }
    public long? Difference { get; set; }
    public bool Blind { get; set; }
    public string CountedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LanPurchaseOrderDto
{
    public string SyncUuid { get; set; } = "";
    public string Number { get; set; } = "";
    public string SupplierName { get; set; } = "";
    public string SupplierPhone { get; set; } = "";
    public string SupplierAddress { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public DateTime OrderDate { get; set; }
    public DateTime? ExpectedDate { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string Note { get; set; } = "";
    public long Total { get; set; }
    public string OutletCode { get; set; } = "";
    public List<LanPurchaseOrderItemDto> Items { get; set; } = new();
}

public sealed class LanPurchaseOrderItemDto
{
    public string Barcode { get; set; } = "";
    public string Name { get; set; } = "";
    public long Qty { get; set; }
    public long UnitCost { get; set; }
    public long ReceivedQty { get; set; }
    public long LineTotal { get; set; }
    public string UnitName { get; set; } = "";
    public long UnitFactor { get; set; } = 1;
}

public sealed class LanTransferDto
{
    public string SyncUuid { get; set; } = "";
    public string Number { get; set; } = "";
    public string ProductBarcode { get; set; } = "";
    public string FromLocationCode { get; set; } = "";
    public string ToLocationCode { get; set; } = "";
    public long Qty { get; set; }
    public long UnitCost { get; set; }
    public string Note { get; set; } = "";
    public string OperatorName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
