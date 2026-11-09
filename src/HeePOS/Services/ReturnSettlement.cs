using HeePOS.Models;

namespace HeePOS.Services;

public static class ReturnSettlement
{
    // Stable cumulative allocation preserves every rupiah across lines and partial returns.
    public static long LineAllocation(Sale sale, SaleItem item)
        => Allocate(sale, item, sale.Total);

    public static long Allocate(Sale sale, SaleItem item, long amount)
    {
        var weight = sale.Items.Sum(i => i.LineTotal);
        if (weight <= 0 || sale.Total < 0) throw new InvalidOperationException("Nilai transaksi tidak valid untuk retur.");
        long before = 0;
        foreach (var line in sale.Items.OrderBy(i => i.Id))
        {
            if (line.Id == item.Id)
                return (long)decimal.Floor((decimal)amount * (before + line.LineTotal) / weight)
                     - (long)decimal.Floor((decimal)amount * before / weight);
            before = checked(before + line.LineTotal);
        }
        throw new InvalidOperationException("Barang retur tidak ditemukan.");
    }

    public static long ItemRefund(Sale sale, SaleItem item, long qty)
    {
        if (qty < 0 || qty > item.ReturnableQty || item.Qty <= 0)
            throw new InvalidOperationException("Jumlah retur tidak valid.");
        if (qty == 0) return 0;
        var cumulative = (long)decimal.Floor((decimal)LineAllocation(sale, item) * (item.ReturnedQty + qty) / item.Qty);
        return Math.Max(0, cumulative - item.RefundedAmount);
    }
}
