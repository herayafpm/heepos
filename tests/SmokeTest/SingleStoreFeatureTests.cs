using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;
using HeePOS.ViewModels;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SmokeTest;
internal static partial class Program
{
    private static void TestSingleStoreFeatures(SettingsRepository settings, string temp)
    {
        bool Reject(Action action) { try { action(); return false; } catch(InvalidOperationException) { return true; } }
        var members = new MemberRepository(); var products = new ProductRepository(); var sales = new SaleRepository();
        var member = new Member { Name = "Loyalty feature", Points = 20 }; members.Save(member);
        var product = new Product { Barcode = "LOYALTY-NEW", Name = "Loyalty item", Stock = 50, CostPrice = 1000, SellPrice = 10000 }; products.Save(product);
        Check("Saldo awal member baru tercatat", members.GetPointHistory(member.Id).Single().Balance == 20);
        var before = LoyaltyRules.Read(settings);
        Check("Aturan poin menolak nol dan negatif", Reject(() => LoyaltyRules.Save(settings,0,100)) && Reject(() => LoyaltyRules.Save(settings,10000,-1)) && LoyaltyRules.Read(settings) == before);
        LoyaltyRules.Save(settings,5000,200);
        var rules = LoyaltyRules.Read(new SettingsRepository());
        Check("Aturan poin tersimpan lintas instance", rules == new LoyaltyRules(5000,200) && rules.Earn(19800)==3 && rules.Discount(1)==200);
        Sale Make() => new() { Subtotal=20000, MemberDiscount=200, Total=19800, MemberId=member.Id, MemberName=member.Name,
            PointsEarned=3, PointsRedeemed=1, LoyaltyPolicy=rules,
            Items = { new SaleItem { ProductId=product.Id, Barcode=product.Barcode, Name=product.Name, Qty=2, UnitPrice=10000, UnitCost=1000, LineTotal=20000 } },
            Payments = { new SalePayment { Method="Transfer",Amount=19800,Detail="Bank Uji 123456 a.n. Pemilik Uji" } } };
        var sale=sales.CreateSale(Make()); var entry=members.GetPointHistory(member.Id)[0];
        Check("Perolehan dan penukaran poin memiliki referensi dan saldo", entry.Earned==3 && entry.Redeemed==1 && entry.Balance==22 && entry.Reference==sale.Number);
        member.Name="Updated profile"; members.Save(member);
        Check("Edit profil lama tidak menimpa saldo poin dan belanja", members.GetById(member.Id)!.Points==22 && members.GetById(member.Id)!.TotalSpend==19800);
        var loaded=sales.GetSale(sale.Id)!;
        Check("Rekening tujuan tersimpan pada pembayaran dan struk", loaded.Payments[0].Detail.Contains("123456"));
        var receipt=new ReceiptService(settings).BuildDocument(loaded);
        Check("Struk mencantumkan rekening transfer", new TextRange(receipt.ContentStart,receipt.ContentEnd).Text.Contains("123456"));
        var count=members.GetPointHistory(member.Id).Count;
        LoyaltyRules.Save(settings,10000,100);
        Check("Perubahan aturan menolak keranjang lama tanpa mutasi poin", Reject(()=>sales.CreateSale(Make())) && members.GetPointHistory(member.Id).Count==count && products.GetById(product.Id)!.Stock==48);
        sales.CreateReturn(sale.Id,new Dictionary<long,long> { [sale.Items[0].Id]=1 },true,"Retur aturan lama");
        Check("Retur memakai poin asli setelah aturan berubah", members.GetPointHistory(member.Id)[0] is { Kind:"Retur", Earned:-1, Redeemed:0, Balance:21 });
        var historyCount=members.GetPointHistory(member.Id).Count;
        using(var c=Db.Open()) { using var cmd=c.CreateCommand(); cmd.CommandText="CREATE TRIGGER reject_loyalty BEFORE INSERT ON member_point_history BEGIN SELECT RAISE(ABORT,'point failure'); END";cmd.ExecuteNonQuery(); }
        bool failed=false;
        try { sales.CreateReturn(sale.Id,new Dictionary<long,long> { [sale.Items[0].Id]=1 },true,"rollback"); } catch(SqliteException) { failed=true; }
        using(var c=Db.Open()) { using var cmd=c.CreateCommand(); cmd.CommandText="DROP TRIGGER reject_loyalty";cmd.ExecuteNonQuery(); }
        Check("Kegagalan ledger rollback retur stok dan poin", failed && members.GetPointHistory(member.Id).Count==historyCount && products.GetById(product.Id)!.Stock==49);
        var reports=new OperationalReportRepository();
        var stock=reports.Load(OperationalReportKind.Stock,DateTime.Today,DateTime.Today);
        Check("Laporan stok memuat snapshot valuasi dan produk",stock.Body.Contains("LOYALTY-NEW") && stock.Body.Contains("Total nilai persediaan"));
        var memberReport=reports.Load(OperationalReportKind.Members,DateTime.Today,DateTime.Today);
        Check("Laporan member memuat saldo dan mutasi periode",memberReport.Body.Contains("Updated profile") && memberReport.Body.Contains("Diperoleh 2"));
        var transfer=reports.Load(OperationalReportKind.Transfers,DateTime.Today,DateTime.Today);
        Check("Laporan transfer mempertahankan rekening historis",transfer.Body.Contains("123456") && transfer.Body.Contains(sale.Number));
        var excluded=reports.Load(OperationalReportKind.Transfers,DateTime.Today.AddDays(1),DateTime.Today.AddDays(1));
        Check("Laporan transfer menghormati periode",!excluded.Body.Contains(sale.Number));
        var purchase=reports.Load(OperationalReportKind.Purchases,DateTime.Today,DateTime.Today);
        Check("Laporan pembelian membedakan pesanan dan penerimaan",purchase.Body.Contains("bukan pembayaran") && purchase.Body.Contains("Total pesanan selain batal"));
        Check("Periode laporan invalid ditolak",Reject(()=>reports.Load(OperationalReportKind.Stock,DateTime.Today,DateTime.Today.AddDays(-1))));
        using(var cancelled=new CancellationTokenSource()) { cancelled.Cancel(); bool stopped=false; try { reports.Load(OperationalReportKind.Stock,DateTime.Today,DateTime.Today,cancelled.Token); } catch(OperationCanceledException) { stopped=true; } Check("Laporan stok dapat dibatalkan",stopped); }
        var snapshot=Path.Combine(temp,"loyalty-backup.db");
        using(var c=Db.Open()) using(var target=new SqliteConnection("Data Source="+snapshot)) { target.Open(); c.BackupDatabase(target); }
        Check("Backup skema 7 dan ledger diterima validator",new RestoreService().Validate(snapshot).IsValid);
        // Isolated WPF previews use synthetic data only.
        var output=Environment.GetEnvironmentVariable("HEEPOS_QA_OUTPUT");
        if(!string.IsNullOrEmpty(output))
        {
            Directory.CreateDirectory(output);
            var window=new MemberPointsWindow(members.GetById(member.Id)!);
            RenderInventoryVisual((FrameworkElement)window.Content,860,490,Path.Combine(output,"member-points.png")); window.Close();
            var split=new SplitPaymentDialog(10000,settings);
            RenderInventoryVisual((FrameworkElement)split.Content,480,600,Path.Combine(output,"split-transfer.png")); split.Close();
            var rulesWindow=new LoyaltyRulesWindow(settings);
            RenderInventoryVisual((FrameworkElement)rulesWindow.Content,470,340,Path.Combine(output,"member-rules.png")); rulesWindow.Close();
            var reportWindow=new TextReportWindow(stock.Title,stock.Body,()=>{});
            RenderInventoryVisual((FrameworkElement)reportWindow.Content,810,590,Path.Combine(output,"stock-report.png")); reportWindow.Close();
            Check("Pratinjau dialog poin aturan transfer dan laporan terbentuk",true);
        }
    }
}
