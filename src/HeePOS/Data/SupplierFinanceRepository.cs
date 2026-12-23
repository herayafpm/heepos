using System.Text;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed class SupplierFinanceRepository
{
    private const string InvoiceSelect = """
        SELECT i.*,s.name supplier_name,COALESCE(po.number,'') po_number,
            COALESCE((SELECT SUM(amount) FROM supplier_payments WHERE invoice_id=i.id),0) paid,
            COALESCE((SELECT SUM(total) FROM supplier_returns WHERE invoice_id=i.id),0) returned,
            COALESCE((SELECT SUM(refund_amount) FROM supplier_returns WHERE invoice_id=i.id),0) +
            COALESCE((SELECT SUM(amount) FROM supplier_refund_receipts WHERE invoice_id=i.id),0) refunded
        FROM supplier_invoices i JOIN suppliers s ON s.id=i.supplier_id
        LEFT JOIN purchase_orders po ON po.id=i.purchase_order_id
        """;

    public List<SupplierInvoice> GetInvoices(string query = "", bool unpaidOnly = false, int offset = 0)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open(); using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT * FROM ({InvoiceSelect})
            WHERE ($q='' OR instr(lower(supplier_name || ' ' || number || ' ' || supplier_reference || ' ' || po_number),lower($q))>0)
                AND ($unpaid=0 OR total-returned-paid+refunded<>0)
            ORDER BY due_date,id LIMIT 101 OFFSET $offset
            """;
        cmd.AddParam("$q", query.Trim()); cmd.AddParam("$unpaid", unpaidOnly ? 1 : 0); cmd.AddParam("$offset", Math.Max(0,offset));
        using var r = cmd.ExecuteReader(); var list = new List<SupplierInvoice>(); while(r.Read()) list.Add(Map(r)); return list;
    }

    internal static List<SupplierInvoice> ReadOpenInvoices(SqliteConnection conn, SqliteTransaction? tx)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = $"SELECT * FROM ({InvoiceSelect}) WHERE total-returned-paid+refunded<>0 ORDER BY due_date,id";
        using var r = cmd.ExecuteReader(); var list = new List<SupplierInvoice>();
        while (r.Read()) list.Add(Map(r));
        return list;
    }

    public SupplierInvoice GetInvoice(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open(); return GetInvoice(conn, null, id);
    }
    private static SupplierInvoice GetInvoice(SqliteConnection conn, SqliteTransaction? tx, long id)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction=tx; cmd.CommandText=InvoiceSelect+" WHERE i.id=$id"; cmd.AddParam("$id",id);
        using var r=cmd.ExecuteReader(); return r.Read() ? Map(r) : throw new InvalidOperationException("Tagihan tidak ditemukan.");
    }

    public void AddOpeningInvoice(long supplierId, string reference, DateTime date, DateTime due, long amount, string note)
    {
        if (amount <= 0 || string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(note))
            throw new InvalidOperationException("Isi nomor faktur, saldo utang positif, dan keterangan saldo awal/faktur lain.");
        using var conn=Db.Open(); using var tx=conn.BeginTransaction();
        OperatorSession.ValidateManager(conn,tx);
        AddInvoice(conn,tx,supplierId,null,reference,date,due,amount,note);
        tx.Commit();
    }

    internal static long AddInvoice(SqliteConnection conn, SqliteTransaction tx, long supplierId, long? poId,
        string reference, DateTime date, DateTime due, long amount, string note)
    {
        if (amount<0 || due.Date<date.Date || reference.Trim().Length>100 || note.Length>1000)
            throw new InvalidOperationException("Periksa nominal, nomor faktur (maksimal 100 karakter), catatan, dan jatuh tempo tagihan.");
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="SELECT COUNT(*) FROM suppliers WHERE id=$supplier AND is_active=1"; cmd.AddParam("$supplier",supplierId);
        if (Convert.ToInt64(cmd.ExecuteScalar())!=1) throw new InvalidOperationException("Pemasok tidak ditemukan atau nonaktif.");
        var number=DocumentNumbers.Next(conn,tx,"BILL",DateTime.Now);
        cmd.CommandText="""
            INSERT INTO supplier_invoices(number,supplier_id,purchase_order_id,supplier_reference,invoice_date,due_date,total,note,sync_uuid)
            VALUES($number,$supplier,$po,$ref,$date,$due,$total,$note,$uuid) RETURNING id
            """;
        var invoiceUuid = SyncIds.NewUuid();
        cmd.AddParam("$number",number); cmd.AddParam("$po",poId); cmd.AddParam("$ref",reference.Trim());
        cmd.AddParam("$date",Db.Iso(date.Date)); cmd.AddParam("$due",Db.Iso(due.Date)); cmd.AddParam("$total",amount); cmd.AddParam("$note",note.Trim());
        cmd.AddParam("$uuid", invoiceUuid);
        var id=Convert.ToInt64(cmd.ExecuteScalar());
        SyncRepository.EnqueueOutbox(conn, tx, "supplier_invoice", invoiceUuid, id.ToString());
        AuditLog.Write(conn,tx,"supplier.invoice",$"{number} · {amount:N0} · pemasok #{supplierId}"); return id;
    }

    public void Pay(long invoiceId, long amount, string method, string reference)
    {
        if (amount<=0 || method is not ("Tunai" or "Transfer") || reference.Trim().Length>200)
            throw new InvalidOperationException("Isi pembayaran positif, metode Tunai/Transfer dan referensi maksimal 200 karakter.");
        if (method=="Transfer" && string.IsNullOrWhiteSpace(reference))
            throw new InvalidOperationException("Isi referensi/bukti pembayaran transfer.");
        using var conn=Db.Open(); using var tx=conn.BeginTransaction();
        OperatorSession.ValidateManager(conn,tx);
        var invoice=GetInvoice(conn,tx,invoiceId);
        if (amount>invoice.Balance) throw new InvalidOperationException($"Pembayaran melebihi sisa utang {Money.Format(invoice.Balance)}. Muat ulang tagihan.");
        var shift=CashMovement(conn,tx,method,-amount,"Bayar pemasok · "+invoice.Number);
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="INSERT INTO supplier_payments(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid) VALUES($id,$amount,$method,$ref,$now,$shift,$uuid) RETURNING id";
        var paymentUuid = SyncIds.NewUuid();
        cmd.AddParam("$id",invoiceId); cmd.AddParam("$amount",amount); cmd.AddParam("$method",method); cmd.AddParam("$ref",reference.Trim());
        cmd.AddParam("$now",Db.Iso(DateTime.Now)); cmd.AddParam("$shift",shift); cmd.AddParam("$uuid", paymentUuid);
        var paymentId = Convert.ToInt64(cmd.ExecuteScalar());
        SyncRepository.EnqueueOutbox(conn, tx, "supplier_payment", paymentUuid, paymentId.ToString());
        AuditLog.Write(conn,tx,"supplier.payment",$"{invoice.Number} · {amount:N0} · {method}"); tx.Commit();
        AppLog.Info("supplier", $"payment invoice={invoice.Number} amount={amount} method={method}");
    }

    public List<SupplierReturnLine> GetReturnLines(long invoiceId)
    {
        OperatorSession.RequireManager();
        using var conn=Db.Open(); using var tx=conn.BeginTransaction(deferred:true);
        var lines=GetReturnLines(conn,tx,invoiceId); tx.Commit(); return lines;
    }
    private static List<SupplierReturnLine> GetReturnLines(SqliteConnection conn, SqliteTransaction tx, long invoiceId)
    {
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT ri.id,pi.product_id,ri.batch_id,pi.name,pi.unit_name,pi.unit_factor,ri.qty,ri.unit_cost,
                b.qty_remaining,b.expiry_date,p.unit,
                COALESCE((SELECT SUM(qty) FROM supplier_return_items WHERE receipt_item_id=ri.id),0) returned_qty
            FROM purchase_receipt_items ri JOIN purchase_order_items pi ON pi.id=ri.po_item_id
            JOIN product_batches b ON b.id=ri.batch_id JOIN products p ON p.id=pi.product_id WHERE ri.invoice_id=$id ORDER BY ri.id
            """;
        cmd.AddParam("$id",invoiceId); using var r=cmd.ExecuteReader(); var rows=new List<SupplierReturnLine>();
        while(r.Read()) rows.Add(new SupplierReturnLine {
            ReceiptItemId=r.GetInt64(0),ProductId=r.GetInt64(1),BatchId=r.GetInt64(2),Name=r.GetString(3),Unit=r.GetString(4),
            Factor=r.GetInt64(5),ReceivedQty=r.GetInt64(6),UnitCost=r.GetInt64(7),BatchStock=r.GetInt64(8),
            ExpiryLabel=r.IsDBNull(9)?"Belum diketahui":r.GetString(9),BaseUnit=r.GetString(10),ReturnedQty=r.GetInt64(11)
        }); return rows;
    }

    public void Return(long invoiceId, IReadOnlyList<SupplierReturnRequest> requests, string refundMethod, string note, string refundReference = "", long? expectedBalance = null)
    {
        if (requests.Count==0 || requests.Any(i=>i.Qty<=0) || requests.Select(i=>i.ReceiptItemId).Distinct().Count()!=requests.Count ||
            string.IsNullOrWhiteSpace(note) || note.Trim().Length>1000 || refundMethod is not ("Tunai" or "Transfer" or "Belum diterima"))
            throw new InvalidOperationException("Isi barang retur, alasan (maksimal 1000 karakter), dan metode pengembalian dana.");
        using var conn=Db.Open(); using var tx=conn.BeginTransaction();
        OperatorSession.ValidateManager(conn,tx);
        var invoice=GetInvoice(conn,tx,invoiceId); var available=GetReturnLines(conn,tx,invoiceId);
        if (expectedBalance.HasValue && invoice.Balance != expectedBalance.Value)
            throw new InvalidOperationException("Saldo tagihan berubah. Tutup dialog dan muat ulang sebelum mengonfirmasi potongan utang/refund.");
        var selected=requests.Select(req=> {
            var row=available.SingleOrDefault(i=>i.ReceiptItemId==req.ReceiptItemId)
                ?? throw new InvalidOperationException("Barang retur bukan bagian dari faktur ini.");
            if (req.ExpectedReturnedQty.HasValue && req.ExpectedReturnedQty.Value != row.ReturnedQty)
                throw new InvalidOperationException("Rincian retur berubah. Muat ulang untuk memeriksa nilai retur terkini.");
            if(req.Qty>row.ReturnableQty) throw new InvalidOperationException($"Retur {row.Name} melebihi jumlah diterima/sisa batch. Muat ulang tagihan.");
            return (Row:row,Qty:req.Qty,Amount:row.CreditFor(req.Qty));
        }).ToList();
        var total=selected.Sum(i=>i.Amount); var refund=Math.Max(0,checked(total-invoice.Balance));
        if (refund>0 && refundMethod=="Transfer" && string.IsNullOrWhiteSpace(refundReference))
            throw new InvalidOperationException("Isi referensi refund transfer yang telah diterima.");
        if (refundReference.Length>200) throw new InvalidOperationException("Referensi refund maksimal 200 karakter.");
        if (refundMethod == "Belum diterima") refund = 0;
        var returnNote = note.Trim() + (string.IsNullOrWhiteSpace(refundReference) ? "" : " · Referensi refund: " + refundReference.Trim());
        var now=Db.Iso(DateTime.Now); var number=DocumentNumbers.Next(conn,tx,"PR",DateTime.Now);
        long? shift=refund>0 ? CashMovement(conn,tx,refundMethod,refund,"Refund pemasok · "+number) : null;
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            INSERT INTO supplier_returns(number,invoice_id,total,refund_amount,refund_method,note,created_at,shift_id,sync_uuid)
            VALUES($number,$invoice,$total,$refund,$method,$note,$now,$shift,$uuid) RETURNING id
            """;
        var returnUuid = SyncIds.NewUuid();
        cmd.AddParam("$number",number); cmd.AddParam("$invoice",invoiceId); cmd.AddParam("$total",total); cmd.AddParam("$refund",refund);
        cmd.AddParam("$method",refund>0?refundMethod:""); cmd.AddParam("$note",returnNote); cmd.AddParam("$now",now); cmd.AddParam("$shift",shift);
        cmd.AddParam("$uuid", returnUuid);
        var returnId=Convert.ToInt64(cmd.ExecuteScalar());
        SyncRepository.EnqueueOutbox(conn, tx, "supplier_return", returnUuid, returnId.ToString());
        foreach(var item in selected)
        {
            var baseQty=item.Qty;
            var product=ProductRepository.GetForUpdate(conn,tx,item.Row.ProductId) ?? throw new InvalidOperationException("Produk tidak ditemukan.");
            if(product.Stock<baseQty) throw new InvalidOperationException("Stok tidak cukup untuk retur.");
            using var line=conn.CreateCommand(); line.Transaction=tx;
            line.CommandText="UPDATE product_batches SET qty_remaining=qty_remaining-$qty WHERE id=$batch AND qty_remaining >= $qty";
            line.AddParam("$qty",baseQty); line.AddParam("$batch",item.Row.BatchId);
            if(line.ExecuteNonQuery()!=1) throw new InvalidOperationException("Stok batch berubah. Muat ulang retur.");
            // Preserve average carrying cost. Supplier credit uses the original purchase cost.
            line.CommandText="UPDATE products SET stock=stock-$qty,updated_at=$now WHERE id=$product";
            line.AddParam("$now",now); line.AddParam("$product",item.Row.ProductId); line.ExecuteNonQuery();
            ProductRepository.InsertMovement(conn,item.Row.ProductId,-baseQty,"supplier-return",number,product.CostPrice,note,tx);
            line.CommandText="INSERT INTO supplier_return_items(return_id,receipt_item_id,qty,amount) VALUES($ret,$receipt,$count,$amount)";
            line.AddParam("$ret",returnId); line.AddParam("$receipt",item.Row.ReceiptItemId); line.AddParam("$count",item.Qty); line.AddParam("$amount",item.Amount); line.ExecuteNonQuery();
        }
        AuditLog.Write(conn,tx,"supplier.return",$"{number} · {invoice.Number} · {total:N0} · refund {refund:N0}"); tx.Commit();
        AppLog.Info("supplier", $"return invoice={invoice.Number} number={number} total={total} refund={refund} method={refundMethod}");
    }

    private static long? CashMovement(SqliteConnection conn, SqliteTransaction tx, string method, long amount, string note)
    {
        if(method!="Tunai") return null;
        var shift=CashDrawerRepository.GetOpenShiftId(conn,tx)
            ?? throw new InvalidOperationException("Buka shift kas terlebih dahulu untuk pembayaran/refund pemasok tunai.");
        CashDrawerRepository.AddMovement(conn,tx,shift,amount<0?"supplier-payment":"supplier-refund",amount,note,Db.Iso(DateTime.Now)); return shift;
    }

    public void ReceiveRefund(long invoiceId, long amount, string method, string reference)
    {
        if(amount<=0 || method is not ("Tunai" or "Transfer") || reference.Length>200 || (method=="Transfer" && string.IsNullOrWhiteSpace(reference)))
            throw new InvalidOperationException("Isi nominal positif, metode dan referensi transfer.");
        using var c=Db.Open(); using var tx=c.BeginTransaction();
        OperatorSession.ValidateManager(c,tx);
        var invoice=GetInvoice(c,tx,invoiceId);
        if(amount>invoice.PendingRefund) throw new InvalidOperationException("Nominal melebihi refund yang belum diterima. Muat ulang tagihan.");
        var shift=CashMovement(c,tx,method,amount,"Refund pemasok · "+invoice.Number);
        using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText="INSERT INTO supplier_refund_receipts(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid) VALUES($id,$a,$m,$r,$now,$s,$uuid) RETURNING id";
        var refundUuid = SyncIds.NewUuid();
        q.AddParam("$id",invoiceId); q.AddParam("$a",amount); q.AddParam("$m",method); q.AddParam("$r",reference.Trim());
        q.AddParam("$now",Db.Iso(DateTime.Now)); q.AddParam("$s",shift); q.AddParam("$uuid", refundUuid);
        var refundId = Convert.ToInt64(q.ExecuteScalar());
        SyncRepository.EnqueueOutbox(c, tx, "supplier_refund", refundUuid, refundId.ToString());
        AuditLog.Write(c,tx,"supplier.refund.receive",$"{invoice.Number} · {amount:N0} · {method}"); tx.Commit();
        AppLog.Info("supplier", $"refund invoice={invoice.Number} amount={amount} method={method}");
    }

    public string GetStatement(long invoiceId)
    {
        OperatorSession.RequireManager();
        using var conn=Db.Open(); using var tx=conn.BeginTransaction(deferred:true);
        var i=GetInvoice(conn,tx,invoiceId); var text=new StringBuilder();
        text.AppendLine($"{i.Number} · {i.SupplierName}\nFaktur pemasok: {i.SupplierReference}\nPO: {i.PurchaseOrderNumber}\nTanggal: {i.InvoiceDate:dd/MM/yyyy} · Jatuh tempo: {i.DueDate:dd/MM/yyyy}\n{i.Note}\n");
        text.AppendLine($"Tagihan: {Money.Format(i.Total)}\nRetur: {Money.Format(i.Returned)}\nPembayaran: {Money.Format(i.Paid)}\nRefund diterima: {Money.Format(i.Refunded)}\nMenunggu refund: {Money.Format(i.PendingRefund)}\nSisa utang: {Money.Format(i.Balance)} · {i.StatusLabel}\n");
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT created_at,'Pembayaran',amount,method,reference FROM supplier_payments WHERE invoice_id=$id
            UNION ALL SELECT created_at,'Retur',total,refund_method,number || ' · ' || note || ' · refund ' || refund_amount
            FROM supplier_returns WHERE invoice_id=$id
            UNION ALL SELECT created_at,'Refund diterima',amount,method,reference FROM supplier_refund_receipts WHERE invoice_id=$id ORDER BY 1
            """;
        cmd.AddParam("$id",invoiceId); using(var r=cmd.ExecuteReader()) while(r.Read())
            text.AppendLine($"{Db.ParseDate(r.GetString(0)):dd/MM/yyyy HH:mm} · {r.GetString(1)} · {Money.Format(r.GetInt64(2))} · {r.GetString(3)} · {r.GetString(4)}");
        text.AppendLine("\nBARANG RETUR");
        cmd.CommandText="""
            SELECT sr.number,pi.name,sri.qty,p.unit,sri.amount,b.expiry_date FROM supplier_return_items sri
            JOIN supplier_returns sr ON sr.id=sri.return_id JOIN purchase_receipt_items ri ON ri.id=sri.receipt_item_id
            JOIN purchase_order_items pi ON pi.id=ri.po_item_id JOIN product_batches b ON b.id=ri.batch_id JOIN products p ON p.id=pi.product_id
            WHERE sr.invoice_id=$id ORDER BY sr.id,sri.id
            """;
        using(var r=cmd.ExecuteReader()) while(r.Read()) text.AppendLine($"{r.GetString(0)} · {r.GetString(1)} · {r.GetInt64(2):N0} {r.GetString(3)} · {Money.Format(r.GetInt64(4))} · kedaluwarsa {(r.IsDBNull(5)?"belum diketahui":r.GetString(5))}");
        tx.Commit(); return text.ToString();
    }

    public string GetDebtSummary()
    {
        OperatorSession.RequireManager();
        using var conn=Db.Open(); using var tx=conn.BeginTransaction(deferred:true);
        using var cmd=conn.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText=$"SELECT * FROM ({InvoiceSelect}) WHERE total-returned-paid+refunded<>0 ORDER BY supplier_name,due_date,id";
        var text=new StringBuilder($"POSISI UTANG PEMASOK\nDimuat {DateTime.Now:dd/MM/yyyy HH:mm:ss}\nSaldo saat ini, termasuk pemasok nonaktif.\n\n");
        long total=0,overdue=0,pending=0; int count=0;
        using(var r=cmd.ExecuteReader()) while(r.Read())
        {
            var invoice=Map(r); pending=checked(pending+invoice.PendingRefund); count++; total=checked(total+invoice.Balance);
            if(invoice.DueDate.Date<DateTime.Today)overdue=checked(overdue+invoice.Balance);
            text.AppendLine($"{invoice.SupplierName} · {invoice.Number} · {invoice.SupplierReference}\nJatuh tempo {invoice.DueDate:dd/MM/yyyy} · {Money.Format(invoice.Balance)} · {invoice.StatusLabel} · menunggu refund {Money.Format(invoice.PendingRefund)}\n");
        }
        text.AppendLine($"{count:N0} tagihan terbuka\nRefund belum diterima {Money.Format(pending)}\nTotal utang {Money.Format(total)}\nLewat jatuh tempo {Money.Format(overdue)}");
        tx.Commit(); return text.ToString();
    }

    private static SupplierInvoice Map(SqliteDataReader r)=>new() {
        Id=r.GetInt64(r.GetOrdinal("id")),Number=r.GetString(r.GetOrdinal("number")),SupplierId=r.GetInt64(r.GetOrdinal("supplier_id")),
        SupplierName=r.GetString(r.GetOrdinal("supplier_name")),PurchaseOrderNumber=r.GetString(r.GetOrdinal("po_number")),
        SupplierReference=r.GetString(r.GetOrdinal("supplier_reference")),InvoiceDate=Db.ParseDate(r.GetString(r.GetOrdinal("invoice_date"))),
        DueDate=Db.ParseDate(r.GetString(r.GetOrdinal("due_date"))),Total=r.GetInt64(r.GetOrdinal("total")),Paid=r.GetInt64(r.GetOrdinal("paid")),
        Returned=r.GetInt64(r.GetOrdinal("returned")),Refunded=r.GetInt64(r.GetOrdinal("refunded")),Note=r.GetString(r.GetOrdinal("note"))
    };
}
