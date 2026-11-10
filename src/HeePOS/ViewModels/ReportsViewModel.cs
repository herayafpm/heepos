using System.Collections.ObjectModel;
using System.Text;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class ReportsViewModel : ObservableObject, IRefreshable
{
    private readonly ReportRepository _reports;
    private readonly ReceiptService _receipt;
    private readonly DialogService _dialogs;

    private DateTime _fromDate = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _toDate = DateTime.Today;
    private ReportSummary _summary = new();
    private string _status = "";
    private DateTime _loadedFrom, _loadedTo;
    private bool _hasSnapshot;

    public ReportsViewModel(ReportRepository reports, ReceiptService receipt, DialogService dialogs)
    {
        _reports = reports;
        _receipt = receipt;
        _dialogs = dialogs;

        PurchaseReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Purchases));
        MemberReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Members));
        StockReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Stock));
        TransferReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Transfers));
        RefreshCommand = new RelayCommand(Refresh);
        PrintCommand = new RelayCommand(Print);
        ExportCommand = new RelayCommand(ExportExcel);
        TodayCommand = new RelayCommand(() => { FromDate = DateTime.Today; ToDate = DateTime.Today; Refresh(); });
        MonthCommand = new RelayCommand(() =>
        {
            FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToDate = DateTime.Today;
            Refresh();
        });

        _loadedFrom = FromDate; _loadedTo = ToDate;
        Status = "Pilih periode lalu muat laporan.";
    }

    public ObservableCollection<DailyPoint> Daily { get; } = new();
    public ObservableCollection<TopProduct> TopProducts { get; } = new();
    public ObservableCollection<PaymentBreakdown> Payments { get; } = new();

    public RelayCommand PurchaseReportCommand { get; }
    public RelayCommand MemberReportCommand { get; }
    public RelayCommand StockReportCommand { get; }
    public RelayCommand TransferReportCommand { get; }
    private void ShowOperational(OperationalReportKind kind)
    {
        var from = FromDate.Date; var to = ToDate.Date;
        try
        {
            var report = BackgroundOperationWindow.Run(System.Windows.Application.Current?.MainWindow, "Memuat Laporan",
                (progress, cancellation) => new OperationalReportRepository().Load(kind, from, to, cancellation));
            new TextReportWindow(report.Title, report.Body, () => _receipt.PrintReport(report.Title, report.Body))
                { Owner = System.Windows.Application.Current?.MainWindow }.ShowDialog();
        }
        catch (OperationCanceledException) { Status = "Pemuatan laporan dibatalkan."; }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Laporan"); }
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand PrintCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand TodayCommand { get; }
    public RelayCommand MonthCommand { get; }

    public DateTime FromDate { get => _fromDate; set => Set(ref _fromDate, value); }
    public DateTime ToDate { get => _toDate; set => Set(ref _toDate, value); }
    public string Status { get => _status; set => Set(ref _status, value); }

    public ReportSummary Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public string PeriodLabel => $"{FromDate:dd/MM/yyyy} — {ToDate:dd/MM/yyyy}";

    public void Refresh() => TryRefresh();

    private bool TryRefresh()
    {
        if (ToDate.Date < FromDate.Date) ToDate = FromDate;
        var from = FromDate.Date; var to = ToDate.Date;
        try
        {
            var snapshot = BackgroundOperationWindow.Run(System.Windows.Application.Current?.MainWindow, "Memuat Laporan",
                (progress, cancellation) => _reports.LoadSnapshot(from, to, cancellation, progress));
            Apply(snapshot);
            return true;
        }
        catch (OperationCanceledException) { Status = _hasSnapshot ? "Pemuatan dibatalkan; laporan sebelumnya tetap ditampilkan." : "Pemuatan dibatalkan; belum ada laporan yang dimuat."; return false; }
        catch (Exception ex) { _dialogs.Error("Gagal memuat laporan: " + ex.Message, "Laporan"); return false; }
    }

    private void Apply(ReportSnapshot snapshot)
    {
        _loadedFrom = snapshot.From; _loadedTo = snapshot.To; _hasSnapshot = true;
        Summary = snapshot.Summary;
        Daily.Clear(); foreach (var point in snapshot.Daily) Daily.Add(point);
        TopProducts.Clear(); foreach (var item in snapshot.TopProducts) TopProducts.Add(item);
        Payments.Clear(); foreach (var payment in snapshot.Payments) Payments.Add(payment);
        OnPropertyChanged(nameof(PeriodLabel));
        Status = $"Laporan {PeriodLabel}";
    }

    private void ExportExcel()
    {
        if (ToDate.Date < FromDate.Date) ToDate = FromDate;
        var from = FromDate.Date; var to = ToDate.Date;
        var storeName = _receipt.StoreName;
        var path = _dialogs.SaveFile("Excel Workbook (*.xlsx)|*.xlsx", $"Laporan-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx",
            "Ekspor Laporan ke Excel");
        if (path is null) return;
        try
        {
            var snapshot = BackgroundOperationWindow.Run(System.Windows.Application.Current?.MainWindow, "Ekspor Laporan",
                (progress, cancellation) =>
                {
                    var data = _reports.LoadSnapshot(from, to, cancellation, progress);
                    ReportExcelExporter.Export(path, storeName, from, to, data.Summary, data.Daily,
                        data.TopProducts, data.Payments, cancellation, progress);
                    return data;
                });
            Apply(snapshot);
            Status = "Laporan diekspor ke " + path;
            _dialogs.Info("Laporan berhasil diekspor ke Excel:\n\n" + path, "Ekspor Laporan");
        }
        catch (OperationCanceledException) { Status = "Ekspor dibatalkan; file tujuan dan laporan sebelumnya tetap disimpan."; }
        catch (Exception ex) { _dialogs.Error("Gagal mengekspor laporan: " + ex.Message, "Ekspor Laporan"); }
    }

    private void Print()
    {
        if (!TryRefresh()) return;
        var builder = new StringBuilder();
        builder.AppendLine($"Periode: {PeriodLabel}");
        builder.AppendLine();
        builder.AppendLine($"Transaksi          : {Summary.Transactions:N0}");
        builder.AppendLine($"Penjualan kotor    : {Money.Format(Summary.GrossSales)}");
        builder.AppendLine($"Diskon             : {Money.Format(Summary.Discounts)}");
        builder.AppendLine($"Pajak              : {Money.Format(Summary.Tax)}");
        builder.AppendLine($"Penjualan bersih   : {Money.Format(Summary.NetSales)}");
        builder.AppendLine($"Laba kotor         : {Money.Format(Summary.Profit)}");
        builder.AppendLine($"Retur              : {Summary.Returns:N0} transaksi, {Money.Format(Summary.Refunds)}");
        builder.AppendLine("Penjualan bersih termasuk pajak, setelah retur pada tanggal retur.");
        builder.AppendLine("Biaya barang dibalik hanya jika barang kembali ke stok.");
        builder.AppendLine();

        builder.AppendLine("RINCIAN HARIAN");
        foreach (var day in Daily)
            builder.AppendLine($"{day.Date:dd/MM/yyyy}  {day.Transactions,4} trx  {Money.Format(day.Total)}");

        if (Payments.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("METODE PEMBAYARAN");
            foreach (var payment in Payments)
                builder.AppendLine($"{payment.Method,-12} {payment.Transactions,4} trx  {Money.Format(payment.Total)}");
        }

        if (TopProducts.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("PRODUK TERLARIS");
            var no = 1;
            foreach (var product in TopProducts)
                builder.AppendLine($"{no++,2}. {product.Name}  {product.Qty:N0} x  {Money.Format(product.Revenue)}");
        }

        try
        {
            _receipt.PrintReport("LAPORAN PENJUALAN", builder.ToString());
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Cetak Laporan");
        }
    }
}
