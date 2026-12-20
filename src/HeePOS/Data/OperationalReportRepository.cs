using System.Text;
using HeePOS.Services;

namespace HeePOS.Data;

public enum OperationalReportKind { Purchases, Members, Stock, Transfers, SlowMoving, Credit, Margin, BestSellers, Categories, Hourly, Weekday }
public sealed record OperationalReport(string Title, string Body);

public sealed class OperationalReportRepository
{
    private static readonly string[] Days = ["Minggu", "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu"];

    public OperationalReport Load(OperationalReportKind kind, DateTime from, DateTime to, CancellationToken cancellation = default)
    {
        OperatorSession.RequireManager();
        if (to.Date < from.Date) throw new InvalidOperationException("Tanggal akhir mendahului tanggal awal.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction(deferred: true);
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.AddParam("$from", Db.Iso(from.Date)); cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        var now = DateTime.Now;
        var text = new StringBuilder();
        string title;
        long total = 0; int count = 0;
        var accounts = new SortedDictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        switch(kind)
        {
            case OperationalReportKind.Purchases:
                title = "LAPORAN PEMBELIAN";
                text.AppendLine($"PO bertanggal {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}. Nilai pesanan bukan pembayaran pemasok.");
                text.AppendLine("Diterima/sisa merupakan posisi kumulatif saat laporan dimuat, bukan penerimaan dalam periode.");
                cmd.CommandText = """
                    SELECT p.number,s.name,p.status,p.total,
                        COALESCE((SELECT SUM(i.received_qty*i.unit_cost) FROM purchase_order_items i WHERE i.purchase_order_id=p.id),0)
                    FROM purchase_orders p JOIN suppliers s ON s.id=p.supplier_id
                    WHERE p.order_date >= $from AND p.order_date < $to ORDER BY p.order_date,p.id
                    """;
                // order_date may be stored as a date without time.
                cmd.Parameters["$from"].Value = from.Date.ToString("yyyy-MM-dd");
                cmd.Parameters["$to"].Value = to.Date.AddDays(1).ToString("yyyy-MM-dd");
                break;
            case OperationalReportKind.Members:
                title = "LAPORAN MEMBER";
                text.AppendLine("Saldo poin dan total belanja kumulatif saat laporan dimuat, termasuk member nonaktif.");
                text.AppendLine($"Mutasi poin periode {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}; tidak termasuk saldo awal. Retur/void bertanda negatif.");
                cmd.CommandText = """
                    SELECT m.code,m.name,m.is_active,m.points,m.total_spend,
                        COALESCE((SELECT SUM(h.earned) FROM member_point_history h WHERE h.member_id=m.id AND h.created_at >= $from AND h.created_at < $to AND h.kind IN ('Penjualan','Retur','Pembatalan')),0),
                        COALESCE((SELECT SUM(h.redeemed) FROM member_point_history h WHERE h.member_id=m.id AND h.created_at >= $from AND h.created_at < $to AND h.kind IN ('Penjualan','Retur','Pembatalan')),0)
                    FROM members m ORDER BY m.name COLLATE NOCASE,m.id
                    """;
                break;
            case OperationalReportKind.Stock:
                title = "LAPORAN STOK";
                text.AppendLine("Posisi stok saat laporan dimuat, termasuk produk nonaktif. Filter periode tidak berlaku.");
                text.AppendLine("Nilai persediaan = stok × harga beli rata-rata saat ini. Bukan valuasi historis.");
                cmd.CommandText = """
                    SELECT p.barcode,p.name,p.is_active,p.stock,p.min_stock,p.cost_price,p.unit,
                        COALESCE((SELECT SUM(b.qty_remaining) FROM product_batches b WHERE b.product_id=p.id AND b.expiry_date IS NOT NULL AND b.expiry_date < $today),0)
                    FROM products p WHERE p.is_stockless=0 ORDER BY p.name COLLATE NOCASE,p.id
                    """;
                cmd.AddParam("$today", now.ToString("yyyy-MM-dd"));
                break;
            case OperationalReportKind.Transfers:
                title = "LAPORAN TRANSFER";
                text.AppendLine($"Penerimaan transfer penjualan aktif {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}.");
                text.AppendLine("Nominal bruto sebelum retur; void dikecualikan. Bukan bukti settlement bank. Detail lama yang belum dicatat tidak direkonstruksi.");
                cmd.CommandText = """
                    SELECT s.number,s.created_at,p.detail,p.amount FROM sale_payments p JOIN sales s ON s.id=p.sale_id
                    WHERE p.method='Transfer' AND s.status='Completed' AND s.created_at >= $from AND s.created_at < $to ORDER BY s.created_at,s.id,p.id
                    """;
                break;
            case OperationalReportKind.SlowMoving:
                title = "LAPORAN STOK LAMBAT / MATI";
                text.AppendLine($"Produk aktif yang masih berstok tetapi tidak terjual {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy} (penjualan selesai; void dikecualikan).");
                text.AppendLine("Modal tertahan = stok × harga beli rata-rata saat ini. Urut dari modal terbesar. Gunakan periode yang cukup panjang (mis. 30–90 hari).");
                cmd.CommandText = """
                    SELECT p.barcode,p.name,p.stock,p.unit,p.cost_price,
                        (SELECT MAX(s.created_at) FROM sale_items si JOIN sales s ON s.id=si.sale_id
                         WHERE si.product_id=p.id AND s.status='Completed')
                    FROM products p
                    WHERE p.is_active=1 AND p.stock>0 AND NOT EXISTS(
                        SELECT 1 FROM sale_items si JOIN sales s ON s.id=si.sale_id
                        WHERE si.product_id=p.id AND s.status='Completed' AND s.created_at >= $from AND s.created_at < $to)
                    ORDER BY p.stock*p.cost_price DESC,p.name COLLATE NOCASE,p.id
                    """;
                break;
            case OperationalReportKind.Margin:
                title = "LAPORAN LABA PER PRODUK";
                text.AppendLine($"Penjualan selesai {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}, bersih dari retur. Void dikecualikan.");
                text.AppendLine("Pendapatan = nilai baris setelah diskon barang (sebelum diskon transaksi/pajak). Modal = jumlah bersih × harga beli saat transaksi. Urut dari laba terbesar.");
                cmd.CommandText = """
                    SELECT MAX(si.barcode),MAX(si.name),
                        SUM(si.qty-si.returned_qty),
                        SUM(si.line_total-COALESCE((SELECT SUM(r.amount) FROM sale_return_items r WHERE r.sale_item_id=si.id),0)),
                        SUM((si.qty-si.returned_qty)*si.unit_cost)
                    FROM sale_items si JOIN sales s ON s.id=si.sale_id
                    WHERE s.status='Completed' AND s.created_at >= $from AND s.created_at < $to
                    GROUP BY si.product_id
                    HAVING SUM(si.qty-si.returned_qty)>0
                    ORDER BY SUM(si.line_total-COALESCE((SELECT SUM(r.amount) FROM sale_return_items r WHERE r.sale_item_id=si.id),0))-SUM((si.qty-si.returned_qty)*si.unit_cost) DESC,MAX(si.name)
                    """;
                break;
            case OperationalReportKind.Credit:
                title = "LAPORAN PIUTANG KASBON";
                text.AppendLine("Saldo kasbon per member saat laporan dimuat; filter periode tidak berlaku. Positif = berutang ke toko, negatif = kelebihan bayar.");
                cmd.CommandText = """
                    SELECT m.code,m.name,SUM(e.amount) balance,m.credit_limit,MAX(e.created_at)
                    FROM members m JOIN member_credit_entries e ON e.member_id=m.id
                    GROUP BY m.id HAVING SUM(e.amount)<>0 ORDER BY balance DESC,m.name COLLATE NOCASE
                    """;
                break;
            case OperationalReportKind.BestSellers:
                title = "LAPORAN PRODUK TERLARIS";
                text.AppendLine($"Semua produk terjual {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}, bersih dari retur; void dikecualikan. Urut dari jumlah terjual terbanyak (satuan dasar).");
                text.AppendLine("Pendapatan = nilai baris setelah diskon barang (sebelum diskon transaksi/pajak). Laba = pendapatan - modal saat transaksi.");
                cmd.CommandText = """
                    SELECT MAX(si.barcode),MAX(si.name),
                        SUM(si.qty-si.returned_qty),
                        SUM(si.line_total-COALESCE((SELECT SUM(r.amount) FROM sale_return_items r WHERE r.sale_item_id=si.id),0)),
                        SUM((si.qty-si.returned_qty)*si.unit_cost),
                        COUNT(DISTINCT si.sale_id)
                    FROM sale_items si JOIN sales s ON s.id=si.sale_id
                    WHERE s.status='Completed' AND s.created_at >= $from AND s.created_at < $to
                    GROUP BY si.product_id
                    HAVING SUM(si.qty-si.returned_qty)>0
                    ORDER BY 3 DESC,4 DESC,2 COLLATE NOCASE
                    """;
                break;
            case OperationalReportKind.Categories:
                title = "LAPORAN PENJUALAN PER KATEGORI";
                text.AppendLine($"Penjualan selesai {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}, bersih dari retur; void dikecualikan. Kategori mengikuti data produk saat ini.");
                text.AppendLine("Pendapatan = nilai baris setelah diskon barang (sebelum diskon transaksi/pajak). Urut dari pendapatan terbesar.");
                cmd.CommandText = """
                    SELECT COALESCE(NULLIF(TRIM(p.category),''),'Tanpa kategori') AS kategori,
                        SUM(si.qty-si.returned_qty),
                        SUM(si.line_total-COALESCE((SELECT SUM(r.amount) FROM sale_return_items r WHERE r.sale_item_id=si.id),0)) AS revenue,
                        SUM((si.qty-si.returned_qty)*si.unit_cost)
                    FROM sale_items si JOIN sales s ON s.id=si.sale_id LEFT JOIN products p ON p.id=si.product_id
                    WHERE s.status='Completed' AND s.created_at >= $from AND s.created_at < $to
                    GROUP BY kategori COLLATE NOCASE
                    HAVING SUM(si.qty-si.returned_qty)>0
                    ORDER BY revenue DESC,kategori COLLATE NOCASE
                    """;
                break;
            case OperationalReportKind.Hourly:
            case OperationalReportKind.Weekday:
                var hourly = kind == OperationalReportKind.Hourly;
                title = hourly ? "LAPORAN PENJUALAN PER JAM" : "LAPORAN PENJUALAN PER HARI";
                text.AppendLine($"Transaksi selesai {from:dd/MM/yyyy} s.d. {to:dd/MM/yyyy}; void dikecualikan. Nilai sebelum retur.");
                text.AppendLine(hourly ? "Untuk melihat jam ramai dan mengatur jadwal kasir." : "Untuk melihat hari ramai dan menyiapkan stok.");
                cmd.CommandText = (hourly
                    ? "SELECT CAST(substr(created_at,12,2) AS INTEGER) AS slot"
                    : "SELECT CAST(strftime('%w',substr(created_at,1,10)) AS INTEGER) AS slot") + """
                    ,COUNT(*),SUM(total) FROM sales
                    WHERE status='Completed' AND created_at >= $from AND created_at < $to
                    GROUP BY slot ORDER BY slot
                    """;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        text.AppendLine($"Dimuat: {now:dd/MM/yyyy HH:mm:ss}"); text.AppendLine();
        using(var row = cmd.ExecuteReader())
        while(row.Read())
        {
            cancellation.ThrowIfCancellationRequested(); count++;
            switch(kind)
            {
                case OperationalReportKind.Purchases:
                    var ordered = row.GetInt64(3); var received = row.GetInt64(4);
                    if (row.GetString(2) != "Cancelled") total = checked(total + ordered);
                    var status = row.GetString(2) switch { "Draft" => "Draf", "Ordered" => "Dipesan", "PartiallyReceived" => "Diterima sebagian", "Received" => "Diterima", "Cancelled" => "Batal", var other => other };
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)} · {status}\nPesanan {Money.Format(ordered)} · Diterima {Money.Format(received)} · Belum diterima {Money.Format(checked(ordered-received))}");
                    break;
                case OperationalReportKind.Members:
                    total = checked(total + row.GetInt64(3));
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)} · {(row.GetInt64(2)==1 ? "Aktif" : "Nonaktif")}\nSaldo {row.GetInt64(3):N0} poin · Belanja kumulatif {Money.Format(row.GetInt64(4))} · Diperoleh {row.GetInt64(5):N0} · Ditukar {row.GetInt64(6):N0}");
                    break;
                case OperationalReportKind.Stock:
                    var value = checked(row.GetInt64(3)*row.GetInt64(5)); total = checked(total + value);
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)} · {(row.GetInt64(2)==1 ? "Aktif" : "Nonaktif")}\nStok {row.GetInt64(3):N0} {row.GetString(6)} · Minimum {row.GetInt64(4):N0}{(row.GetInt64(3)<=row.GetInt64(4) ? " · STOK RENDAH" : "")} · Kedaluwarsa {row.GetInt64(7):N0} · Nilai {Money.Format(value)}");
                    break;
                case OperationalReportKind.SlowMoving:
                    var tied = checked(row.GetInt64(2)*row.GetInt64(4)); total = checked(total + tied);
                    var last = row.IsDBNull(5) ? "belum pernah terjual" : "terakhir terjual " + Db.ParseDate(row.GetString(5)).ToString("dd/MM/yyyy");
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)}\nStok {row.GetInt64(2):N0} {row.GetString(3)} · Modal tertahan {Money.Format(tied)} · {last}");
                    break;
                case OperationalReportKind.Margin:
                    var revenue = row.GetInt64(3); var cost = row.GetInt64(4); var profit = checked(revenue - cost);
                    total = checked(total + profit);
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)}\nTerjual {row.GetInt64(2):N0} · Pendapatan {Money.Format(revenue)} · Modal {Money.Format(cost)} · Laba {Money.Format(profit)}" + (revenue > 0 ? $" ({profit * 100m / revenue:0.#}%)" : ""));
                    break;
                case OperationalReportKind.BestSellers:
                    var sold = row.GetInt64(3); var margin = checked(sold - row.GetInt64(4));
                    total = checked(total + sold);
                    text.AppendLine($"{count}. {row.GetString(1)} · {row.GetString(0)}\nTerjual {row.GetInt64(2):N0} dalam {row.GetInt64(5):N0} transaksi · Pendapatan {Money.Format(sold)} · Laba {Money.Format(margin)}");
                    break;
                case OperationalReportKind.Categories:
                    var sales = row.GetInt64(2); total = checked(total + sales);
                    text.AppendLine($"{row.GetString(0)}\nTerjual {row.GetInt64(1):N0} · Pendapatan {Money.Format(sales)} · Laba {Money.Format(checked(sales - row.GetInt64(3)))}");
                    break;
                case OperationalReportKind.Hourly:
                case OperationalReportKind.Weekday:
                    var amount = row.GetInt64(2); total = checked(total + amount);
                    var label = kind == OperationalReportKind.Hourly
                        ? $"{row.GetInt64(0):00}.00 - {row.GetInt64(0):00}.59"
                        : Days[(int)row.GetInt64(0)];
                    text.AppendLine($"{label}\n{row.GetInt64(1):N0} transaksi · {Money.Format(amount)} · rata-rata {Money.Format(amount / row.GetInt64(1))}");
                    break;
                case OperationalReportKind.Credit:
                    total = checked(total + row.GetInt64(2));
                    text.AppendLine($"{row.GetString(0)} · {row.GetString(1)}\n{(row.GetInt64(2) >= 0 ? "Utang" : "Kelebihan bayar")} {Money.Format(Math.Abs(row.GetInt64(2)))} · Batas {Money.Format(row.GetInt64(3))} · aktivitas terakhir {Db.ParseDate(row.GetString(4)):dd/MM/yyyy}");
                    break;
                case OperationalReportKind.Transfers:
                    total = checked(total + row.GetInt64(3));
                    var account = string.IsNullOrWhiteSpace(row.GetString(2)) ? "Rekening belum tercatat" : row.GetString(2);
                    accounts[account] = checked(accounts.GetValueOrDefault(account) + row.GetInt64(3));
                    text.AppendLine($"{row.GetString(0)} · {Db.ParseDate(row.GetString(1)):dd/MM/yyyy HH:mm}\n{(string.IsNullOrWhiteSpace(row.GetString(2)) ? "Rekening belum tercatat" : row.GetString(2))} · {Money.Format(row.GetInt64(3))}");
                    break;
            }
            text.AppendLine();
        }
        if (kind == OperationalReportKind.Transfers)
        {
            text.AppendLine("RINGKASAN PER REKENING");
            foreach(var account in accounts) text.AppendLine($"{account.Key}: {Money.Format(account.Value)}");
        }
        text.AppendLine($"Jumlah baris: {count:N0}");
        text.AppendLine(kind switch {
            OperationalReportKind.Members => $"Total saldo: {total:N0} poin",
            OperationalReportKind.Stock => "Total nilai persediaan: " + Money.Format(total),
            OperationalReportKind.Purchases => "Total pesanan selain batal: " + Money.Format(total),
            OperationalReportKind.SlowMoving => "Total modal tertahan: " + Money.Format(total),
            OperationalReportKind.Margin => "Total laba kotor produk: " + Money.Format(total),
            OperationalReportKind.Credit => "Total piutang bersih: " + Money.Format(total),
            OperationalReportKind.BestSellers or OperationalReportKind.Categories => "Total pendapatan barang: " + Money.Format(total),
            OperationalReportKind.Hourly or OperationalReportKind.Weekday => "Total nilai transaksi: " + Money.Format(total),
            _ => "Total transfer bruto: " + Money.Format(total) });
        tx.Commit(); return new(title, text.ToString());
    }
}
