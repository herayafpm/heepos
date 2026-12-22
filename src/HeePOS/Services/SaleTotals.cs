using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Verifies the financial summary supplied by the checkout screen before it is
/// persisted. The repository is the trust boundary; a caller must not be able to
/// store a total, tax amount, or discount that does not match the line items.
/// </summary>
public static class SaleTotals
{
    public static void Verify(Sale sale)
    {
        if (sale.Subtotal < 0 || sale.ItemDiscountTotal < 0 || sale.TransactionDiscount < 0 ||
            sale.MemberDiscount < 0 || sale.TierDiscount < 0 || sale.PromoDiscount < 0 || sale.VoucherDiscount < 0 ||
            sale.GiftCardAmount < 0 || sale.TaxAmount < 0 || sale.TaxRate < 0 || sale.TaxRate > 100)
            throw new InvalidOperationException("Ringkasan transaksi tidak valid.");

        if (sale.Subtotal != sale.Items.Sum(i => i.LineTotal))
            throw new InvalidOperationException("Subtotal transaksi tidak sesuai dengan rincian barang.");

        if (sale.ItemDiscountTotal != sale.Items.Sum(i => i.DiscountAmount))
            throw new InvalidOperationException("Total diskon barang tidak sesuai dengan rincian.");

        if (sale.TransactionDiscount > sale.Subtotal)
            throw new InvalidOperationException("Diskon transaksi melebihi subtotal.");

        var baseAmount = Math.Max(0, sale.Subtotal - sale.TransactionDiscount - sale.MemberDiscount -
            sale.TierDiscount - sale.PromoDiscount - sale.VoucherDiscount);
        long expectedTax = 0;
        long expectedTotal = baseAmount;

        if (sale.TaxRate > 0 && baseAmount > 0)
        {
            if (sale.TaxIncluded)
            {
                expectedTax = Money.Round(baseAmount * sale.TaxRate / (100m + sale.TaxRate));
                expectedTotal = baseAmount;
            }
            else
            {
                expectedTax = Money.Round(baseAmount * sale.TaxRate / 100m);
                expectedTotal = baseAmount + expectedTax;
            }
        }

        if (sale.TaxAmount != expectedTax)
            throw new InvalidOperationException("Nominal pajak tidak sesuai dengan tarif dan subtotal.");

        if (sale.Rounding != 0)
        {
            if (sale.Rounding < 0 || sale.Rounding >= CashRounding.MaxStep || sale.Rounding >= expectedTotal ||
                (expectedTotal - sale.Rounding) % CashRounding.MinStep != 0)
                throw new InvalidOperationException("Pembulatan tunai tidak valid.");
            expectedTotal -= sale.Rounding;
        }

        if (sale.Total != expectedTotal)
            throw new InvalidOperationException("Total transaksi tidak sesuai dengan perhitungan.");
    }
}
