using HeePOS.Models;

namespace HeePOS.Services;

public static class PaymentSettlement
{
    // Amount is money tendered. All change must come from the cash portion.
    public static long CalculateChange(long total, IReadOnlyCollection<SalePayment> payments)
    {
        if (total <= 0) throw new InvalidOperationException("Total transaksi harus lebih dari nol.");
        if (payments.Count == 0 || payments.Any(p =>
                p.Amount <= 0 || p.Method is not ("Tunai" or "QRIS" or "Transfer" or "Kasbon" or "Gift Card")))
            throw new InvalidOperationException("Metode atau nominal pembayaran tidak valid.");
        var kasbon = payments.Where(p => p.Method == "Kasbon").ToList();
        if (kasbon.Count > 1 || kasbon.Any(p => p.Amount > total))
            throw new InvalidOperationException("Kasbon hanya satu baris dan tidak boleh melebihi total transaksi.");

        var paid = payments.Sum(p => p.Amount);
        if (paid < total)
            throw new InvalidOperationException("Pembayaran masih kurang dari total transaksi.");
        var change = checked(paid - total);
        var cash = payments.Where(p => p.Method == "Tunai").Sum(p => p.Amount);
        if (change > cash)
            throw new InvalidOperationException("Pembayaran nontunai melebihi total transaksi. Kembalian hanya berasal dari tunai.");
        return change;
    }
}
