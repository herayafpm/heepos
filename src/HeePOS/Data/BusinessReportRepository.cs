using System.Text;
using HeePOS.Infrastructure;
using HeePOS.Services;
namespace HeePOS.Data;

public sealed class BusinessReportRepository
{
    public void AddExpense(string category,long amount,string method,string reference,string note)
    {
        OperatorSession.RequireManager();
        if(string.IsNullOrWhiteSpace(category)||category.Length>80||amount<=0||method is not ("Tunai" or "Transfer")||reference.Length>200||string.IsNullOrWhiteSpace(note)||note.Length>1000 || (method=="Transfer"&&string.IsNullOrWhiteSpace(reference)))
            throw new InvalidOperationException("Isi kategori, nominal positif, keterangan dan referensi transfer.");
        using var c=Db.Open(); using var tx=c.BeginTransaction();
        OperatorSession.ValidateManager(c, tx);
        long? shift=null; var now=Db.Iso(DateTime.Now);
        if(method=="Tunai") {
            shift=CashDrawerRepository.GetOpenShiftId(c,tx) ?? throw new InvalidOperationException("Buka shift untuk pengeluaran tunai.");
            CashDrawerRepository.AddMovement(c,tx,shift.Value,"operating-expense",-amount,category+" · "+note,now);
        }
        using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText="INSERT INTO operating_expenses(category,amount,method,reference,note,created_at,shift_id,outlet_id) VALUES($c,$a,$m,$r,$n,$t,$s,$outlet)";
        q.AddParam("$outlet", OutletRepository.GetCurrentId(c, tx));
        q.AddParam("$c",category.Trim());q.AddParam("$a",amount);q.AddParam("$m",method);q.AddParam("$r",reference.Trim());q.AddParam("$n",note.Trim());q.AddParam("$t",now);q.AddParam("$s",shift);q.ExecuteNonQuery();
        AuditLog.Write(c,tx,"expense.create",$"{category} · {amount:N0} · {method} · {note}");tx.Commit();
        AppLog.Info("expense", $"create category={category.Trim()} amount={amount} method={method} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");
    }
    public string Load(DateTime from,DateTime to,bool operators,CancellationToken cancellation=default)
    {
        OperatorSession.RequireManager();
        if(to.Date<from.Date)throw new InvalidOperationException("Periode tidak valid.");
        cancellation.ThrowIfCancellationRequested();
        using var c=Db.Open();using var tx=c.BeginTransaction(deferred:true);using var q=c.CreateCommand();q.Transaction=tx;
        q.AddParam("$f",Db.Iso(from.Date));q.AddParam("$t",Db.Iso(to.Date.AddDays(1)));
        var text=new StringBuilder($"Periode {from:dd/MM/yyyy} – {to:dd/MM/yyyy}\n");
        if(operators) {
            text.AppendLine("Penjualan bersih termasuk pajak. Retur di tanggal retur, dikaitkan ke kasir transaksi asal. Void dikecualikan dari periode asal.\n");
            q.CommandText="""
                WITH events AS (
                    SELECT operator_id,operator_name,created_at,total amount,1 transactions,0 refund FROM sales WHERE status='Completed'
                    UNION ALL SELECT s.operator_id,s.operator_name,r.created_at,-r.refund_amount,0,r.refund_amount
                    FROM sale_returns r JOIN sales s ON s.id=r.sale_id WHERE s.status='Completed'
                ) SELECT COALESCE(operator_id,0),CASE WHEN operator_name='' THEN 'Belum tercatat' ELSE operator_name END,
                    SUM(transactions),SUM(amount+refund),SUM(refund),SUM(amount)
                  FROM events WHERE created_at >= $f AND created_at < $t GROUP BY operator_id,operator_name ORDER BY SUM(amount) DESC
                """;
            using var r=q.ExecuteReader();while(r.Read()){cancellation.ThrowIfCancellationRequested();text.AppendLine($"{r.GetString(1)} (ID {r.GetInt64(0)}) · {r.GetInt64(2)} transaksi · sebelum retur {Money.Format(r.GetInt64(3))} · retur {Money.Format(r.GetInt64(4))} · bersih {Money.Format(r.GetInt64(5))}");}
        } else {
            cancellation.ThrowIfCancellationRequested();
            var summary=ReportRepository.ReadSummary(c,tx,from,to);
            q.CommandText="""
                WITH events AS (
                    SELECT category,amount,created_at FROM operating_expenses
                    UNION ALL SELECT e.category,-e.amount,x.created_at
                    FROM expense_cancellations x JOIN operating_expenses e ON e.id=x.expense_id
                ) SELECT category,SUM(amount) FROM events WHERE created_at >= $f AND created_at < $t GROUP BY category ORDER BY category
                """;
            long expenses=0;
            using(var r=q.ExecuteReader())while(r.Read()){cancellation.ThrowIfCancellationRequested();expenses=checked(expenses+r.GetInt64(1));text.AppendLine($"{r.GetString(0)} · {Money.Format(r.GetInt64(1))}");}
            cancellation.ThrowIfCancellationRequested();
            q.CommandText="SELECT COALESCE(SUM(total_cost),0) FROM stock_losses WHERE created_at >= $f AND created_at < $t";
            var losses=Convert.ToInt64(q.ExecuteScalar());
            text.AppendLine($"\nLaba kotor {Money.Format(summary.Profit)}\nBiaya operasional bersih {Money.Format(expenses)}\nKerugian stok tercatat {Money.Format(losses)}\nHasil setelah biaya dan kerugian tercatat {Money.Format(checked(summary.Profit-expenses-losses))}");
            text.AppendLine("Biaya dicatat pada tanggal pengeluaran; pembatalan sebagai nilai negatif pada tanggal pembatalan. Pembatalan periode lalu dapat membuat biaya bersih negatif. Riwayat periode asal tetap utuh.");
            text.AppendLine("Hanya biaya dan kerugian yang dicatat melalui menu khusus. Pembayaran utang pemasok, kas keluar umum dan koreksi stok umum tidak otomatis dihitung.\n");
            q.CommandText="""
                WITH events AS (
                    SELECT e.id,e.created_at,e.category,e.amount,e.method,e.reference,e.note,'Biaya' kind,'' operator_name FROM operating_expenses e
                    UNION ALL SELECT e.id,x.created_at,e.category,-e.amount,e.method,x.reference,x.reason,'Pembatalan',x.operator_name
                    FROM expense_cancellations x JOIN operating_expenses e ON e.id=x.expense_id
                ) SELECT created_at,category,amount,method,reference,note,id,kind,operator_name
                  FROM events WHERE created_at >= $f AND created_at < $t ORDER BY created_at,id,kind
                """;
            using var details=q.ExecuteReader();while(details.Read()){cancellation.ThrowIfCancellationRequested();text.AppendLine($"{details.GetString(0)} · {details.GetString(7)} #{details.GetInt64(6)} · {details.GetString(1)} · {Money.Format(details.GetInt64(2))} · {details.GetString(3)} · {details.GetString(4)} · {details.GetString(5)} · {details.GetString(8)}");}
        }
        cancellation.ThrowIfCancellationRequested();
        tx.Commit();return text.ToString();
    }
}
