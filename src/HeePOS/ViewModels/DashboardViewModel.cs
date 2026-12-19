using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed record DashboardBar(string Label, string ValueLabel, double Height);

public sealed class DashboardViewModel : ObservableObject, IRefreshable
{
    private const double MaxBarHeight = 120;
    private readonly DashboardRepository _repository;
    private DashboardSnapshot _snapshot = new();
    private string _status = "";

    public DashboardViewModel(DashboardRepository repository)
    {
        _repository = repository;
        RefreshCommand = new RelayCommand(Refresh);
    }

    public RelayCommand RefreshCommand { get; }
    public ObservableCollection<DashboardBar> Bars { get; } = new();
    public ObservableCollection<DashboardAlert> Alerts { get; } = new();

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string TodaySales => Money.Format(_snapshot.Today.NetSales);
    public string TodayTransactions => $"{_snapshot.Today.Transactions:N0} transaksi · rata-rata {Money.Format(_snapshot.Today.AverageBasket)}";
    public string TodayProfit => Money.Format(_snapshot.Today.Profit);
    public string ChangeLabel => _snapshot.SalesChangePercent is { } change
        ? $"{(change >= 0 ? "▲" : "▼")} {Math.Abs(change):0.#}% dibanding kemarin"
        : "Belum ada pembanding kemarin";
    public bool ChangeIsNegative => _snapshot.SalesChangePercent < 0;
    public string StockLabel => _snapshot.LowStockCount == 0
        ? "Semua stok aman"
        : $"{_snapshot.LowStockCount:N0} produk menipis · {_snapshot.OutOfStockCount:N0} habis";
    public string ExpiryLabel => _snapshot.ExpiredCount + _snapshot.ExpiringSoonCount == 0
        ? $"Tidak ada batch kedaluwarsa ≤ {DashboardRepository.ExpiryWarningDays} hari"
        : $"{_snapshot.ExpiredCount:N0} batch kedaluwarsa · {_snapshot.ExpiringSoonCount:N0} segera (≤ {DashboardRepository.ExpiryWarningDays} hari)";
    public string ShiftLabel => _snapshot.OpenShiftExpectedCash is { } cash
        ? $"Kas seharusnya {Money.Format(cash)}"
        : "Shift kas belum dibuka";
    public string DebtLabel => _snapshot.SupplierDebt == 0
        ? "Tidak ada utang pemasok"
        : $"Utang {Money.Format(_snapshot.SupplierDebt)}" +
          (_snapshot.OverdueInvoiceCount > 0 ? $" · {Money.Format(_snapshot.SupplierOverdue)} lewat tempo ({_snapshot.OverdueInvoiceCount:N0} faktur)" : "");
    public string CreditLabel => _snapshot.CustomerCredit == 0
        ? "Tidak ada piutang kasbon"
        : $"Piutang kasbon {Money.Format(_snapshot.CustomerCredit)} ({_snapshot.DebtorCount:N0} member)";
    public bool HasAlerts => Alerts.Count > 0;
    public string UpdatedLabel => _snapshot.GeneratedAt == default ? "" : $"Diperbarui {_snapshot.GeneratedAt:HH:mm:ss}";

    public void Refresh()
    {
        try
        {
            _snapshot = _repository.GetSnapshot();
            Status = "";
        }
        catch (Exception ex)
        {
            AppLog.Error("dashboard", "Gagal memuat beranda", ex);
            Status = "Beranda gagal dimuat: " + ex.Message;
            return;
        }

        Bars.Clear();
        var max = _snapshot.Last7Days.Count == 0 ? 0 : _snapshot.Last7Days.Max(d => Math.Max(0, d.Total));
        for (var offset = 6; offset >= 0; offset--)
        {
            var day = DateTime.Today.AddDays(-offset);
            var total = _snapshot.Last7Days.FirstOrDefault(d => d.Date.Date == day)?.Total ?? 0;
            Bars.Add(new DashboardBar(day.ToString("dd/MM"), Money.Format(total),
                max <= 0 ? 2 : Math.Max(2, MaxBarHeight * Math.Max(0, total) / max)));
        }
        Alerts.Clear();
        foreach (var alert in _snapshot.Alerts) Alerts.Add(alert);

        foreach (var name in new[] { nameof(TodaySales), nameof(TodayTransactions), nameof(TodayProfit), nameof(ChangeLabel),
            nameof(ChangeIsNegative), nameof(StockLabel), nameof(ExpiryLabel), nameof(ShiftLabel), nameof(DebtLabel), nameof(CreditLabel),
            nameof(HasAlerts), nameof(UpdatedLabel) })
            OnPropertyChanged(name);
    }
}
