namespace HeePOS.Models;

public sealed class HeldCart
{
    public long Id { get; set; }
    public long Revision { get; set; }
    public string Label { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public long? MemberId { get; set; }
    public long TransactionDiscount { get; set; }
    public string DiscountLabel { get; set; } = "";
    public long PointsToRedeem { get; set; }
    public List<HeldCartLine> Items { get; set; } = new();
    public string Summary => $"{Label} · {UpdatedAt:dd/MM HH:mm} · {Items.Count} baris";
}

public sealed record HeldCartLine(long ProductId, long? UnitId, long Qty, long Discount,
    long? FixedPrice = null, long? ScaleGrams = null);

public sealed class ProductUnit
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    public string Barcode { get; set; } = "";
    public long Factor { get; set; } = 1;
    public long SellPrice { get; set; }
    public bool IsActive { get; set; } = true;
    public string ConversionLabel => $"{Name} (isi {Factor:N0})";
    public string Label => $"{ConversionLabel} · jual {Services.Money.Format(SellPrice)}{(IsActive ? "" : " · nonaktif")}";
}

public sealed class SupplierInvoice
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = "";
    public string PurchaseOrderNumber { get; set; } = "";
    public string SupplierReference { get; set; } = "";
    public DateTime InvoiceDate { get; set; }
    public DateTime DueDate { get; set; }
    public long Total { get; set; }
    public long Paid { get; set; }
    public long Returned { get; set; }
    public long Refunded { get; set; }
    public long Balance => Math.Max(0, checked(Total - Returned - Paid + Refunded));
    public long PendingRefund => Math.Max(0, checked(Returned + Paid - Total - Refunded));
    public string StatusLabel => PendingRefund > 0 ? "Menunggu refund" : Balance == 0 ? "Lunas" : DueDate.Date < DateTime.Today ? "Lewat jatuh tempo" : "Belum lunas";
    public string Note { get; set; } = "";
}

public sealed class SupplierReturnLine
{
    public long ReceiptItemId { get; set; }
    public long ProductId { get; set; }
    public long BatchId { get; set; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public string BaseUnit { get; set; } = "";
    public long Factor { get; set; }
    public long ReceivedQty { get; set; }
    public long ReturnedQty { get; set; }
    public long BatchStock { get; set; }
    public long UnitCost { get; set; }
    public string ExpiryLabel { get; set; } = "";
    public long ReturnableQty => Math.Min(checked(ReceivedQty * Factor - ReturnedQty), BatchStock);
    public long CreditFor(long qty)
    {
        if (qty < 0 || qty > ReturnableQty) throw new InvalidOperationException("Jumlah retur melebihi sisa penerimaan/batch.");
        return checked((long)decimal.Floor((decimal)checked(ReturnedQty + qty) * UnitCost / Factor)
            - (long)decimal.Floor((decimal)ReturnedQty * UnitCost / Factor));
    }
}

public sealed record SupplierReturnRequest(long ReceiptItemId, long Qty, long? ExpectedReturnedQty = null);
