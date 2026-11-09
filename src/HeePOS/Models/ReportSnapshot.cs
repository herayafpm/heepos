namespace HeePOS.Models;

public sealed record ReportSnapshot(DateTime From, DateTime To, ReportSummary Summary,
    IReadOnlyList<DailyPoint> Daily, IReadOnlyList<TopProduct> TopProducts,
    IReadOnlyList<PaymentBreakdown> Payments);
