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

        OperatorReportCommand = new RelayCommand(()=>ShowBusiness(true));
        ExpenseReportCommand = new RelayCommand(()=>ShowBusiness(false));
        AddExpenseCommand = new RelayCommand(AddExpense);
        ExpenseHistoryCommand = new RelayCommand(() => {
            try { OperationsDialogs.Expenses(AppWindows.Owner!, _dialogs, FromDate, ToDate); }
            catch (Exception ex) { _dialogs.Error(ex.Message, "Riwayat biaya"); }
        });
        StockLossReportCommand = new RelayCommand(() => {
            try { OperationsDialogs.LossHistory(AppWindows.Owner!, _dialogs, FromDate, ToDate); }
            catch (Exception ex) { _dialogs.Error(ex.Message, "Kerugian stok"); }
        });
        PurchaseReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Purchases));
        MemberReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Members));
        StockReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Stock));
        TransferReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Transfers));
        MarginReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Margin));
        BestSellerReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.BestSellers));
        CategoryReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Categories));
        HourlyReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Hourly));
        WeekdayReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Weekday));
        CreditReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.Credit));
        SlowMovingReportCommand = new RelayCommand(() => ShowOperational(OperationalReportKind.SlowMoving));
        RefreshCommand = new RelayCommand(Refresh);
        PrintCommand = new RelayCommand(Print);
        SavePdfCommand = new RelayCommand(SavePdf);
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

    public RelayCommand OperatorReportCommand { get; }
    public RelayCommand ExpenseReportCommand { get; }
    public RelayCommand AddExpenseCommand { get; }
    public RelayCommand ExpenseHistoryCommand { get; }
    public RelayCommand StockLossReportCommand { get; }
    private void ShowBusiness(bool operators)
    {
        var from = FromDate.Date; var to = ToDate.Date;
        var title = operators ? "Penjualan bersih per kasir" : "Biaya operasional";
        try
        {
            var body = BackgroundOperationWindow.Run(AppWindows.Owner, "Memuat Laporan",
                (progress, cancellation) => new BusinessReportRepository().Load(from, to, operators, cancellation));
            new TextReportWindow(title, body, () => _receipt.PrintReport(title, body))
                { Owner = AppWindows.Owner }.ShowDialog();
        }
        catch (OperationCanceledException) { Status = "Pemuatan laporan dibatalkan."; }
        catch (Exception ex) { _dialogs.Error(ex.Message, title); }
    }
    private void AddExpense()
    {
        if(!_dialogs.RequireManager())return;
        var d=new TradingDialog("Catat biaya operasional",620,600){Owner=AppWindows.Owner};
        d.Hint("Catat biaya yang sudah dibayar. Tunai mengurangi drawer shift aktif. Jangan catat ulang sebagai kas keluar umum.");
        var category=d.Field("Kategori",new System.Windows.Controls.ComboBox{IsEditable=true,ItemsSource=new[]{"Listrik","Sewa","Gaji","Transportasi","Perlengkapan","Lainnya"},SelectedIndex=0});
        var amount=d.Field("Nominal",MoneyInput.Enable(new HintBox { Hint = "Contoh: 50000" }));
        var method=d.Field("Metode",new System.Windows.Controls.ComboBox{ItemsSource=new[]{"Tunai","Transfer"},SelectedIndex=0});
        var reference=d.Field("Referensi transfer",new HintBox { Hint = "Nomor bukti transfer (jika transfer)", MaxLength=200 });
        var note=d.Field("Keterangan",new HintBox { Hint = "Contoh: Token listrik bulan ini", MaxLength=1000 });
        d.Action("Catat biaya",()=>{
            if(!Money.TryParse(amount.Text,out var value))throw new InvalidOperationException("Nominal tidak valid.");
            if(!_dialogs.Confirm("Catat biaya yang sudah dibayar ini?"))return;
            new BusinessReportRepository().AddExpense(category.Text,value,(string)method.SelectedItem,reference.Text,note.Text);d.DialogResult=true;
        });d.ShowDialog();
    }

    public RelayCommand PurchaseReportCommand { get; }
    public RelayCommand MemberReportCommand { get; }
    public RelayCommand StockReportCommand { get; }
    public RelayCommand TransferReportCommand { get; }
    public RelayCommand SlowMovingReportCommand { get; }
    public RelayCommand CreditReportCommand { get; }
    public RelayCommand BestSellerReportCommand { get; }
    public RelayCommand CategoryReportCommand { get; }
    public RelayCommand HourlyReportCommand { get; }
    public RelayCommand WeekdayReportCommand { get; }
    public RelayCommand MarginReportCommand { get; }
    private void ShowOperational(OperationalReportKind kind)
    {
        var from = FromDate.Date; var to = ToDate.Date;
        try
        {
            var report = BackgroundOperationWindow.Run(AppWindows.Owner, "Memuat Laporan",
                (progress, cancellation) => new OperationalReportRepository().Load(kind, from, to, cancellation));
            new TextReportWindow(report.Title, report.Body, () => _receipt.PrintReport(report.Title, report.Body))
                { Owner = AppWindows.Owner }.ShowDialog();
        }
        catch (OperationCanceledException) { Status = "Pemuatan laporan dibatalkan."; }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Laporan"); }
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand PrintCommand { get; }
    public RelayCommand SavePdfCommand { get; }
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
            var snapshot = BackgroundOperationWindow.Run(AppWindows.Owner, "Memuat Laporan",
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
        if (!_dialogs.RequireManager()) return;
        if (ToDate.Date < FromDate.Date) ToDate = FromDate;
        var from = FromDate.Date; var to = ToDate.Date;
        var storeName = _receipt.StoreName;
        var path = _dialogs.SaveFile("Excel Workbook (*.xlsx)|*.xlsx", $"Laporan-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx",
            "Ekspor Laporan ke Excel");
        if (path is null) return;
        try
        {
            var snapshot = BackgroundOperationWindow.Run(AppWindows.Owner, "Ekspor Laporan",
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

    private string BuildSalesReportText()
    {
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
        return builder.ToString();
    }

    private void Print()
    {
        if (!_dialogs.RequireManager()) return;
        if (!TryRefresh()) return;
        try
        {
            _receipt.PrintReport("LAPORAN PENJUALAN", BuildSalesReportText());
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Cetak Laporan");
        }
    }

    private void SavePdf()
    {
        if (!_dialogs.RequireManager()) return;
        if (!TryRefresh()) return;
        var path = _dialogs.SaveFile("PDF (*.pdf)|*.pdf",
            $"Laporan-{FromDate:yyyyMMdd}-{ToDate:yyyyMMdd}.pdf", "Simpan Laporan PDF");
        if (path is null) return;
        try
        {
            _receipt.SaveReportPdf("LAPORAN PENJUALAN", BuildSalesReportText(), path);
            _dialogs.Info("Laporan PDF disimpan:\n" + path, "Simpan PDF");
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Simpan PDF");
        }
    }
}
