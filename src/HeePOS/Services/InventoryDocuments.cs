using System.Text;
using HeePOS.Models;

namespace HeePOS.Services;

public static class InventoryDocuments
{
    public static string CashShift(CashShiftReport report)
    {
        var shift = report.Shift;
        var body = new StringBuilder();
        body.AppendLine(report.IsFinal ? "LAPORAN Z — HASIL PENUTUPAN KAS" : "LAPORAN X — KAS BERJALAN");
        body.AppendLine($"Shift #{shift.Id} · {shift.OpenedBy}");
        body.AppendLine($"Dibuka: {shift.OpenedAt:dd/MM/yyyy HH:mm:ss}");
        if (shift.ClosedAt.HasValue) body.AppendLine($"Ditutup: {shift.ClosedAt:dd/MM/yyyy HH:mm:ss}");
        body.AppendLine($"Dicetak: {report.CapturedAt:dd/MM/yyyy HH:mm:ss}");
        body.AppendLine($"Kas awal: {Money.Format(shift.OpeningCash)}");
        foreach (var group in report.Movements.GroupBy(m => m.Type))
            body.AppendLine($"{group.First().TypeLabel}: {Money.Format(group.Aggregate(0L, (sum, m) => checked(sum + m.Amount)))}");
        body.AppendLine($"Kas seharusnya: {Money.Format(report.ExpectedCash)}");
        if (report.IsFinal)
        {
            body.AppendLine($"Kas fisik: {Money.Format(shift.ClosingCash ?? 0)}");
            body.AppendLine($"Selisih: {Money.Format(shift.Difference ?? 0)}");
        }
        else body.AppendLine("Snapshot sementara. Mencetak laporan X tidak menutup kas.");
        body.AppendLine($"Catatan shift: {shift.Note}");
        body.AppendLine("Laporan kas tunai. Pembayaran QRIS/transfer tersedia pada Laporan penjualan.");
        body.AppendLine();
        body.AppendLine("RINCIAN GERAKAN KAS");
        foreach (var m in report.Movements)
            body.AppendLine($"{m.CreatedAt:dd/MM HH:mm:ss} · {m.TypeLabel} · {Money.Format(m.Amount)}\n{m.Note}");
        return body.ToString();
    }

    public static string PurchaseOrder(PurchaseOrder order)
    {
        var body = new StringBuilder();
        body.AppendLine($"Nomor: {order.Number} · {order.StatusLabel}");
        body.AppendLine($"Tanggal: {order.OrderDate:dd/MM/yyyy}");
        body.AppendLine($"Pemasok: {order.SupplierName}");
        body.AppendLine($"Perkiraan datang: {(order.ExpectedDate.HasValue ? order.ExpectedDate.Value.ToString("dd/MM/yyyy") : "—")}");
        body.AppendLine();
        foreach (var item in order.Items)
        {
            body.AppendLine($"{item.Barcode} · {item.Name}");
            body.AppendLine($"Pesan {item.Qty:N0} {item.UnitName} (isi {item.UnitFactor:N0}) × {Money.Format(item.UnitCost)} = {Money.Format(item.LineTotal)}");
            body.AppendLine($"Diterima {item.ReceivedQty:N0} · Sisa {item.RemainingQty:N0}");
            body.AppendLine();
        }
        body.AppendLine($"TOTAL PESANAN: {Money.Format(order.Total)}");
        if (!string.IsNullOrWhiteSpace(order.Note)) body.AppendLine($"Catatan: {order.Note}");
        body.AppendLine("Dokumen pemesanan barang. Bukan bukti pembayaran.");
        return body.ToString();
    }

    public static string StockOpname(StockOpname opname)
    {
        var body = new StringBuilder($"Nomor: {opname.Number} · {opname.StatusLabel}\nTanggal: {opname.CreatedAt:dd/MM/yyyy HH:mm}\n\n");
        if (opname.Status == "Draft") body.AppendLine("DRAF — stok belum disesuaikan.");
        foreach (var item in opname.Items)
            body.AppendLine($"{item.Barcode} · {item.Name}\nSistem {item.SystemStock:N0} · Fisik {item.PhysicalStock:N0} · Selisih {item.Difference:+#,0;-#,0;0}\n");
        body.AppendLine($"Produk dihitung: {opname.Items.Count:N0} · Total selisih: {opname.TotalDifference:+#,0;-#,0;0}");
        body.AppendLine($"Catatan: {opname.Note}");
        return body.ToString();
    }
}
