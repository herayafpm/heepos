using HeePOS.Models;

namespace HeePOS.Services;

public static class PaymentSettlement
{
    // Amount is money tendered. All change must come from the cash portion.
    public static long CalculateChange(long total, IReadOnlyCollection<SalePayment> payments)
    {
        if (total <= 0) throw new InvalidOperationException("Total transaksi harus lebih dari nol.");
        if (payments.Count == 0 || payments.Any(p =>
                p.Amount <= 0 || p.Method is not ("Tunai" or "QRIS" or "Transfer" or "Kasbon")))
            throw new InvalidOperationException("Metode atau nominal pembayaran tidak valid.");
        if (payments.Any(p => p.Method == "Kasbon") && (payments.Count != 1 || payments.First().Amount != total))
            throw new InvalidOperationException("Kasbon harus melunasi seluruh total transaksi dan tidak dapat digabung metode lain.");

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
