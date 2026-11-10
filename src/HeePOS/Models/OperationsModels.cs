namespace HeePOS.Models;

public sealed record OperatingExpense(long Id, DateTime CreatedAt, string Category, long Amount,
    string Method, string Reference, string Note, DateTime? CancelledAt, string CancellationReason,
    string CancellationReference, string CancelledBy)
{
    public bool IsCancelled => CancelledAt.HasValue;
    public string StatusLabel => IsCancelled ? "Dibatalkan" : "Aktif";
    public string AmountLabel => Services.Money.Format(Amount);
}

public sealed record StockLoss(long Id, DateTime CreatedAt, long ProductId, long BatchId,
    string ProductName, string Barcode, string Unit, string ExpiryLabel, long Qty, long UnitCost,
    long TotalCost, string Kind, string Reason, string OperatorName)
{
    public string TotalLabel => Services.Money.Format(TotalCost);
}

public sealed record ReorderSuggestion(long ProductId, string Barcode, string Name, string Unit,
    long Stock, long MinStock, long Incoming, long UnitCost, long Target, long SuggestedQty);

public sealed record ReorderRequest(ReorderSuggestion Snapshot, long Qty);
