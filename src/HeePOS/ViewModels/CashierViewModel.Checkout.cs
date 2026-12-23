using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed partial class CashierViewModel
{
    public void Recalculate()
    {
        foreach (var item in Items) item.RefreshPrice(SelectedMember is not null);
        Subtotal = Items.Sum(i => i.LineTotal);
        ItemDiscountTotal = Items.Sum(i => i.DiscountAmount);
        if (TransactionDiscount > Subtotal) TransactionDiscount = Subtotal;

        var maxRedeemable = SelectedMember is null
            ? 0
            : Math.Min(Math.Max(0, SelectedMember.Points),
                Math.Max(0, Subtotal - TransactionDiscount) / _loyaltyRules.RedeemValue);
        if (_pointsToRedeem > maxRedeemable) _pointsToRedeem = maxRedeemable;
        MemberDiscount = _loyaltyRules.Discount(_pointsToRedeem);

        _tierLabel = "";
        var tierPercent = 0;
        _tierPointMultiplier = 10;
        if (SelectedMember is not null)
        {
            var tier = MemberTierRepository.ResolveForMember(SelectedMember.Id);
            tierPercent = tier.DiscountPercent;
            _tierPointMultiplier = tier.PointMultiplier;
            _tierLabel = $"Tier {tier.Name}" + (tierPercent > 0 ? $": diskon {tierPercent}%" : "") +
                         (tier.PointMultiplier != 10 ? $" (poin ×{tier.PointMultiplier / 10m:0.##})" : "");
        }
        TierDiscount = Money.Round(Math.Max(0, Subtotal - TransactionDiscount - MemberDiscount) * (decimal)tierPercent / 100m);

        var promoLines = Items.Where(i => i.UnitFactor == 1)
            .Select(i => new PromoLine(i.Product.Id, i.Qty, i.UnitPrice)).ToList();
        try
        {
            var promo = new BundlePromoRepository().CalculateForCart(promoLines);
            PromoDiscount = promo.Discount;
            _promoLabel = promo.Label;
        }
        catch (Exception ex)
        {
            PromoDiscount = 0;
            _promoLabel = "";
            AppLog.Warning("promo", "Promo bundle gagal dihitung: " + ex.Message);
        }

        VoucherDiscount = 0;
        VoucherMessage = "";
        var code = (VoucherCode ?? "").Trim();
        if (code.Length > 0)
        {
            try
            {
                var quote = new VoucherRepository().Quote(code,
                    Math.Max(0, Subtotal - TransactionDiscount - MemberDiscount - TierDiscount - PromoDiscount),
                    SelectedMember?.Id);
                if (quote is not null)
                {
                    VoucherDiscount = quote.Discount;
                    VoucherMessage = $"Voucher {quote.Code} dipakai: -{Money.Format(quote.Discount)}";
                }
                else VoucherMessage = "Voucher tidak memberi potongan untuk transaksi ini.";
            }
            catch (Exception ex) { VoucherMessage = ex.Message; }
        }

        var baseAmount = Math.Max(0, Subtotal - TransactionDiscount - MemberDiscount - TierDiscount - PromoDiscount - VoucherDiscount);
        long tax = 0;
        long total = baseAmount;

        if (TaxEnabled && TaxRate > 0 && baseAmount > 0)
        {
            if (TaxIncluded)
            {
                tax = Money.Round(baseAmount * TaxRate / (100m + TaxRate));
                total = baseAmount;
            }
            else
            {
                tax = Money.Round(baseAmount * TaxRate / 100m);
                total = baseAmount + tax;
            }
        }

        TaxAmount = tax;
        ExactTotal = total;
        ApplyRounding();

        if (!IsCash) CashReceived = Total;

        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(ItemDiscountTotal));
        OnPropertyChanged(nameof(ItemCount));
        OnPropertyChanged(nameof(TotalQuantity));
        OnPropertyChanged(nameof(TotalDiscount));
        OnPropertyChanged(nameof(HasDiscount));
        OnPropertyChanged(nameof(TaxAmount));
        OnPropertyChanged(nameof(CheckoutHint));
        OnPropertyChanged(nameof(MemberDiscount));
        OnPropertyChanged(nameof(TierDiscount));
        OnPropertyChanged(nameof(TierLabel));
        OnPropertyChanged(nameof(PromoDiscount));
        OnPropertyChanged(nameof(PromoLabel));
        OnPropertyChanged(nameof(HasPromo));
        OnPropertyChanged(nameof(VoucherDiscount));
        OnPropertyChanged(nameof(HasVoucher));
        OnPropertyChanged(nameof(PointsToRedeem));
        OnPropertyChanged(nameof(RedeemLabel));
        OnPropertyChanged(nameof(Change));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        OnPropertyChanged(nameof(IsCash));
        OnPropertyChanged(nameof(IsQris));
        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(TaxEnabled));
        OnPropertyChanged(nameof(TaxRate));
        OnPropertyChanged(nameof(TaxIncluded));
        OnPropertyChanged(nameof(TaxLabel));
        OnPropertyChanged(nameof(TransactionDiscountLabel));

        if (IsQris) BuildQris();
        SaveDraft();
    }

    private void BuildQris()
    {
        QrisImage = null;
        var payload = _settings.QrisPayload;
        if (string.IsNullOrWhiteSpace(payload))
        {
            QrisMessage = "QRIS belum diatur. Atur di menu Pengaturan.";
            return;
        }

        if (Total <= 0)
        {
            QrisMessage = "Tambahkan barang terlebih dahulu.";
            return;
        }

        var modified = QrisService.BuildWithAmount(payload, Total);
        if (modified is null)
        {
            QrisMessage = "QRIS tidak dapat dibuat. Gunakan QRIS asli dan minta pelanggan memasukkan nominal.";
            return;
        }

        try
        {
            QrisImage = UiImages.FromPng(QrisService.GeneratePng(modified, 7));
            QrisMessage = $"Scan QRIS untuk membayar {Money.Format(Total)}.";
        }
        catch (Exception ex)
        {
            QrisMessage = "Gagal membuat QR: " + ex.Message;
        }
    }

    private void SetQuickCash(object? parameter)
    {
        if (parameter is null) return;
        var text = parameter.ToString() ?? "";
        if (text == "exact")
        {
            CashReceived = Total;
            return;
        }
        if (Money.TryParse(text, out var value)) CashReceived = value;
    }

    private bool CanCheckout() => Items.Count > 0 && Total > 0;

    private void OpenPayment()
    {
        if (CommitCart() && CanCheckout()) PaymentRequested?.Invoke();
    }

    private void Checkout()
    {
        if (!CommitCart()) return;
        if (Items.Count == 0)
        {
            _dialogs.Info("Keranjang masih kosong.", "Transaksi");
            return;
        }

        if (IsCash && CashReceived < Total)
        {
            _dialogs.Info($"Uang diterima {Money.Format(CashReceived)} masih kurang dari total {Money.Format(Total)}.",
                "Pembayaran");
            return;
        }

        var method = SelectedPayment?.Name ?? "Tunai";
        if (method == "Kasbon")
        {
            if (SelectedMember is null || SelectedMember.CreditLimit <= 0) { _dialogs.Info("Pilih member dengan batas kasbon.", "Kasbon"); return; }
            if (Total > SelectedMember.CreditAvailable)
            {
                _dialogs.Info($"Melebihi sisa batas kasbon {Money.Format(SelectedMember.CreditAvailable)}. Kurangi belanja atau minta pelunasan.", "Kasbon");
                return;
            }
            if (!_dialogs.Confirm($"Catat {Money.Format(Total)} sebagai utang kasbon {SelectedMember.Name}?", "Kasbon")) return;
        }
        if (method == "QRIS" && string.IsNullOrWhiteSpace(_settings.QrisPayload))
        {
            if (!_dialogs.Confirm("QRIS belum diatur. Tetap catat pembayaran QRIS secara manual?",
                    "Pembayaran QRIS")) return;
        }

        if (method == "Transfer" && SelectedAccount is null)
        {
            _dialogs.Info("Pilih rekening tujuan transfer.", "Pembayaran");
            return;
        }
        if (method == "Gift Card")
        {
            var code = (GiftCardCode ?? "").Trim();
            var card = code.Length == 0 ? null : new GiftCardRepository().GetByCode(code);
            if (card is null) { _dialogs.Info("Masukkan kode gift card yang valid.", "Gift Card"); return; }
            if (!card.Active) { _dialogs.Info("Gift card nonaktif.", "Gift Card"); return; }
            if (card.Balance < Total)
            {
                _dialogs.Info($"Saldo gift card {Money.Format(card.Balance)} kurang dari total {Money.Format(Total)}. Gunakan bayar terpisah.", "Gift Card");
                return;
            }
        }

        var detail = method switch
        {
            "QRIS" => "QRIS (dikonfirmasi manual)",
            "Kasbon" => $"Kasbon {SelectedMember?.Name}",
            "Gift Card" => $"Gift Card {(GiftCardCode ?? "").Trim().ToUpperInvariant()}",
            "Transfer" => SelectedAccount is null
                ? "Transfer (dikonfirmasi manual)"
                : $"{SelectedAccount.Bank} {SelectedAccount.AccountNumber} a.n. {SelectedAccount.AccountName}",
            _ => "Tunai"
        };

        var payments = new List<SalePayment>
        {
            new()
            {
                Method = method,
                Amount = method == "Tunai" ? CashReceived : Total,
                Detail = detail
            }
        };
        CompleteSale(payments, method == "Tunai" ? Change : 0, Rounding);
    }

    private void SplitPayment()
    {
        if (!CommitCart()) return;
        if (Items.Count == 0)
        {
            _dialogs.Info("Keranjang masih kosong.", "Transaksi");
            return;
        }

        var dialog = new Views.SplitPaymentDialog(ExactTotal, _settings, SelectedMember)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        var payments = dialog.Payments;
        var paid = payments.Sum(p => p.Amount);
        if (paid < ExactTotal)
        {
            _dialogs.Info($"Pembayaran {Money.Format(paid)} masih kurang dari total {Money.Format(ExactTotal)}.",
                "Pembayaran");
            return;
        }

        var method = payments.Count == 1 ? payments[0].Method : "Campuran";
        var detail = string.Join(" + ", payments.Select(p => $"{p.Method} {p.Amount:N0}"));
        CompleteSale(payments, Math.Max(0, paid - ExactTotal), rounding: 0);
    }

    private void CompleteSale(List<SalePayment> payments, long change, long rounding)
    {
        try
        {
            var method = payments.Count == 1 ? payments[0].Method : "Campuran";
            var detail = string.Join(" + ", payments.Select(p => $"{p.Method} {p.Amount:N0}"));
            var sale = new Sale
            {
                HeldCartId = _heldCartId, HeldCartRevision = _heldCartRevision,
                Subtotal = Subtotal,
                ItemDiscountTotal = ItemDiscountTotal,
                TransactionDiscount = TransactionDiscount,
                MemberDiscount = MemberDiscount,
                TierDiscount = TierDiscount,
                PromoDiscount = PromoDiscount,
                PromoLabel = _promoLabel,
                VoucherCode = VoucherDiscount > 0 ? VoucherCode.Trim().ToUpperInvariant() : "",
                VoucherDiscount = VoucherDiscount,
                GiftCardCode = payments.Any(p => p.Method == "Gift Card") ? GiftCardCode.Trim().ToUpperInvariant() : "",
                DiscountLabel = TransactionDiscountLabel,
                TaxRate = TaxEnabled ? TaxRate : 0,
                TaxIncluded = TaxIncluded,
                TaxAmount = TaxAmount,
                Total = ExactTotal - rounding,
                Rounding = rounding,
                PaidAmount = payments.Sum(p => p.Amount),
                ChangeAmount = change,
                PaymentMethod = method,
                PaymentDetail = detail,
                MemberId = SelectedMember?.Id,
                MemberName = SelectedMember?.Name ?? "",
                PointsEarned = SelectedMember is null ? 0 : _loyaltyRules.Earn(ExactTotal - rounding) * _tierPointMultiplier / 10,
                PointsRedeemed = PointsToRedeem,
                LoyaltyPolicy = _loyaltyRules,
                ShiftId = _cash.GetOpenShift()?.Id,
                Note = "",
                Items = Items.Select(i => new SaleItem
                {
                    ProductId = i.Product.Id,
                    Barcode = i.Barcode,
                    Name = i.Name,
                    Qty = i.Qty,
                    UnitPrice = i.UnitPrice, IsScalePrice = i.IsScalePrice,
                    UnitId = i.Product.SaleUnit?.Id, UnitName = i.Unit, UnitFactor = i.UnitFactor,
                    UnitCost = checked(i.Product.CostPrice * i.UnitFactor),
                    DiscountAmount = i.DiscountAmount,
                    LineTotal = i.LineTotal
                }).ToList(),
                Payments = payments
            };

            using var approval = !OperatorSession.IsManager && (sale.TransactionDiscount>0 || sale.Items.Any(i=>i.DiscountAmount>0))
                ? _dialogs.ApproveAction("discount-checkout",$"Sahkan diskon transaksi. Total akhir {Money.Format(sale.Total)}; diskon manual {Money.Format(sale.TransactionDiscount + sale.Items.Sum(i=>i.DiscountAmount))}.") : null;
            if(!OperatorSession.IsManager && (sale.TransactionDiscount>0 || sale.Items.Any(i=>i.DiscountAmount>0)) && approval is null) return;
            _sales.CreateSale(sale);
            var drawerError = sale.Payments.Any(p => p.Method == "Tunai" && p.Amount > 0) ? _dialogs.OpenDrawerForSale() : null;
            ClearCart();
            SaleCompleted?.Invoke();
            Status = $"Transaksi {sale.Number} berhasil. Kembalian {Money.Format(sale.ChangeAmount)}." + (drawerError is null ? "" : " " + drawerError);
            _dialogs.ShowPaymentSuccess(sale);
            FocusScanRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Transaksi Gagal");
        }
    }

    private void FindMember()
    {
        var text = (MemberLookupText ?? "").Trim();
        if (text.Length == 0)
        {
            _dialogs.Info("Masukkan kode atau nomor telepon member.", "Member");
            return;
        }

        var member = _members.GetByCodeOrPhone(text);
        if (member is null)
        {
            _dialogs.Info("Member tidak ditemukan.", "Member");
            return;
        }

        SelectedMember = member;
        MemberLookupText = "";
    }

    private void ClearMember()
    {
        SelectedMember = null;
        MemberLookupText = "";
        PointsToRedeem = 0;
    }

    private void RedeemPoints()
    {
        if (SelectedMember is null) return;
        if (PointsToRedeem > 0)
        {
            PointsToRedeem = 0;
            Status = "Penukaran poin dibatalkan.";
            return;
        }

        var max = Math.Min(Math.Max(0, SelectedMember.Points),
            Math.Max(0, Subtotal - TransactionDiscount) / _loyaltyRules.RedeemValue);
        if (max <= 0)
        {
            _dialogs.Info("Poin member tidak cukup untuk ditukar pada transaksi ini.", "Poin Member");
            return;
        }

        if (!_dialogs.Confirm(
                $"Tukar {max:N0} poin menjadi potongan {Money.Format(_loyaltyRules.Discount(max))}?",
                "Tukar Poin")) return;
        PointsToRedeem = max;
        Status = $"Poin ditukar: {Money.Format(_loyaltyRules.Discount(max))}.";
    }
}
