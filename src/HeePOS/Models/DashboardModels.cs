namespace HeePOS.Models;

public sealed record DashboardAlert(string Title, string Detail);

/// <summary>Ringkasan harian untuk halaman Beranda pemilik.</summary>
public sealed class DashboardSnapshot
{
    public DateTime GeneratedAt { get; init; }
    public ReportSummary Today { get; init; } = new();
    public ReportSummary Yesterday { get; init; } = new();
    public IReadOnlyList<DailyPoint> Last7Days { get; init; } = [];
    public int LowStockCount { get; init; }
    public int OutOfStockCount { get; init; }
    public int ExpiringSoonCount { get; init; }
    public int ExpiredCount { get; init; }
    public long? OpenShiftExpectedCash { get; init; }
    public long SupplierDebt { get; init; }
    public long SupplierOverdue { get; init; }
    public int OverdueInvoiceCount { get; init; }
    public long CustomerCredit { get; init; }
    public int DebtorCount { get; init; }
    public IReadOnlyList<DashboardAlert> Alerts { get; init; } = [];

    /// <summary>Selisih penjualan bersih hari ini terhadap kemarin dalam persen; null jika kemarin nol.</summary>
    public decimal? SalesChangePercent => Yesterday.NetSales <= 0 ? null
        : Math.Round((Today.NetSales - Yesterday.NetSales) * 100m / Yesterday.NetSales, 1);
}

public sealed record MemberCreditEntry(long Id, DateTime CreatedAt, string Kind, long Amount, string SaleNumber,
    string Method, string Reference, string Note, string OperatorName)
{
    public string KindLabel => Kind switch
    {
        "Kasbon" => "Belanja kasbon", "Pembayaran" => "Pembayaran", "Retur" => "Retur barang",
        "Pembatalan" => "Pembatalan transaksi", "Koreksi" => "Koreksi saldo", _ => Kind
    };
}

public sealed record MemberDebtor(long MemberId, string Code, string Name, string Phone, long Balance, long Limit, DateTime? LastActivity);
