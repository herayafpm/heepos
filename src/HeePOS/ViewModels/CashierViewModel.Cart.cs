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
    private bool _draftReady;
    private string? _savedDraft = "";

    /// <summary>Menulis keranjang berjalan ke database setiap kali isinya berubah.</summary>
    private void SaveDraft()
    {
        if (!_draftReady) return;
        try
        {
            var payload = Items.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(new HeldCart
            {
                Id = _heldCartId ?? 0, Revision = _heldCartRevision, Label = _heldCartLabel,
                MemberId = SelectedMember?.Id, TransactionDiscount = TransactionDiscount,
                DiscountLabel = TransactionDiscountLabel, PointsToRedeem = PointsToRedeem,
                Items = Items.Select(i => i.ToLine()).ToList()
            });
            if (payload == _savedDraft) return;
            new CartDraftRepository().Save(payload);
            _savedDraft = payload;
        }
        catch (Exception ex) { AppLog.Error("cart", "Keranjang berjalan gagal disimpan", ex); }
    }

    /// <summary>Melanjutkan keranjang yang tertinggal; barang yang tidak bisa dijual lagi dilewati.</summary>
    private void RestoreDraft()
    {
        try
        {
            var cart = new CartDraftRepository().Load();
            if (cart is null) return;
            var skipped = 0;
            foreach (var line in cart.Items)
            {
                var product = _products.GetById(line.ProductId);
                var unit = line.UnitId is long unitId ? new ProductUnitRepository().Get(unitId) : null;
                if (product is not { IsActive: true } || line.Qty <= 0 ||
                    line.UnitId.HasValue && (unit is not { IsActive: true } || unit.ProductId != product.Id))
                { skipped++; continue; }
                product.SaleUnit = unit;
                var item = new CartItem(product, this, line.FixedPrice, line.Qty, line.ScaleGrams);
                Items.Add(item);
                item.DiscountAmount = line.Discount;
            }
            var member = cart.MemberId is long memberId ? _members.GetById(memberId) : null;
            SelectedMember = member is { IsActive: true } ? member : null;
            TransactionDiscount = cart.TransactionDiscount; TransactionDiscountLabel = cart.DiscountLabel;
            _pointsToRedeem = cart.PointsToRedeem;
            if (cart.Id > 0 && Items.Count > 0) { _heldCartId = cart.Id; _heldCartRevision = cart.Revision; _heldCartLabel = cart.Label; }
            SelectedItem = Items.FirstOrDefault();
            Recalculate();
            Status = "Keranjang sebelumnya dipulihkan. Periksa barang dan total sebelum membayar." +
                (skipped > 0 ? $" {skipped} baris dilewati karena produk/satuan sudah tidak aktif." : "");
            _draftReady = true;
            SaveDraft();
        }
        catch (Exception ex) { AppLog.Error("cart", "Keranjang berjalan gagal dipulihkan", ex); }
        finally { _draftReady = true; }
    }

    public void ClearCart()
    {
        _heldCartId = null; _heldCartRevision = 0; _heldCartLabel = "";
        Items.Clear();
        SelectedItem = null;
        TransactionDiscount = 0;
        TransactionDiscountLabel = "";
        MemberDiscount = 0;
        TierDiscount = 0;
        _tierLabel = "";
        PromoDiscount = 0;
        _promoLabel = "";
        VoucherCode = "";
        VoucherDiscount = 0;
        VoucherMessage = "";
        GiftCardCode = "";
        _pointsToRedeem = 0;
        SelectedMember = null;
        MemberLookupText = "";
        CashReceived = 0;
        Status = "Keranjang dikosongkan.";
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        Recalculate();
        FocusScanRequested?.Invoke();
    }

    private void ChooseUnit()
    {
        if (SelectedItem is null) return;
        try {
            if (!CommitCart()) return;
            var original = SelectedItem;
            if (original.IsScalePrice) throw new InvalidOperationException("Barang timbangan tidak dapat diganti satuannya. Hapus lalu scan ulang.");
            var product = _products.GetById(SelectedItem.Product.Id) ?? throw new InvalidOperationException("Produk tidak ditemukan.");
            if (!product.IsActive) throw new InvalidOperationException("Produk sudah nonaktif.");
            var unit = Views.ProductUnitsDialog.Pick(product); if (unit is null) return;
            product.SaleUnit = unit.Id == 0 ? null : unit;
            var merged = Items.FirstOrDefault(i => i != original && i.Product.Id == product.Id && i.Product.SaleUnit?.Id == product.SaleUnit?.Id);
            var qty = checked(original.Qty + (merged?.Qty ?? 0));
            var otherQty = Items.Where(i => i != original && i != merged && i.Product.Id == product.Id).Sum(i => checked(i.Qty * i.UnitFactor));
            if (checked(otherQty + qty * unit.Factor) > CartItem.Available(product))
                throw new InvalidOperationException($"Stok tidak cukup untuk {qty:N0} {unit.Name}. Tersedia {product.Stock:N0} {product.Unit}.");
            var replacement = new CartItem(product, this) { Qty=qty, DiscountAmount=checked(original.DiscountAmount + (merged?.DiscountAmount ?? 0)) };
            if (merged is not null) Items.Remove(merged);
            Items[Items.IndexOf(original)] = replacement; SelectedItem=replacement; Recalculate();
            Status = $"Satuan diubah menjadi {unit.Name}. Periksa jumlah dan total sebelum membayar.";
        } catch(Exception ex) { _dialogs.Error(ex.Message, "Pilih satuan"); }
    }

    private void SaveCart()
    {
        try
        {
            if (!CommitCart()) return;
            if (Items.Any(i => i.IsScalePrice))
                throw new InvalidOperationException("Keranjang berisi barang timbangan (harga dari barcode) dan tidak dapat disimpan. Selesaikan transaksi atau hapus barang timbangan terlebih dahulu.");
            var label = Views.TradingDialog.AskText("Simpan keranjang", "Nama pelanggan / penanda keranjang", string.IsNullOrEmpty(_heldCartLabel) ? $"Keranjang {DateTime.Now:HH:mm}" : _heldCartLabel);
            if (label is null) return;
            new HeldCartRepository().Save(new HeldCart {
                Id = _heldCartId ?? 0, Revision = _heldCartRevision, Label = label,
                MemberId = SelectedMember?.Id, TransactionDiscount = TransactionDiscount,
                DiscountLabel = TransactionDiscountLabel, PointsToRedeem = PointsToRedeem,
                Items = Items.Select(i => new HeldCartLine(i.Product.Id, i.Product.SaleUnit?.Id, i.Qty, i.DiscountAmount)).ToList()
            });
            ClearCart(); Status = $"Keranjang {label} tersimpan. Kasir siap untuk pelanggan berikutnya.";
        }
        catch(Exception ex) { _dialogs.Error(ex.Message, "Simpan keranjang"); }
    }

    private void ResumeCart()
    {
        var loading = false;
        try
        {
            if (Items.Count > 0) return;
            var cart = Views.TradingDialog.PickCart(); if (cart is null) return;
            var rows = new List<CartItem>();
            foreach (var line in cart.Items)
            {
                var product = _products.GetById(line.ProductId);
                if (product is null || !product.IsActive) throw new InvalidOperationException("Keranjang berisi produk nonaktif/hilang. Aktifkan kembali produk atau hapus keranjang tersimpan.");
                if (line.UnitId.HasValue)
                    product.SaleUnit = new ProductUnitRepository().Get(line.UnitId.Value)
                        ?? throw new InvalidOperationException($"Satuan {product.Name} tidak tersedia.");
                if (line.Qty <= 0 || line.Discount < 0 || product.SaleUnit is not null && product.SaleUnit.ProductId != product.Id)
                    throw new InvalidOperationException("Data jumlah/satuan keranjang tidak sesuai.");
                if (product.SaleUnit is { IsActive: false }) throw new InvalidOperationException($"Satuan {product.Name} sudah nonaktif. Aktifkan kembali untuk melanjutkan keranjang.");
                rows.Add(new CartItem(product, this) { Qty = line.Qty, DiscountAmount = line.Discount });
            }
            var member = cart.MemberId.HasValue ? _members.GetById(cart.MemberId.Value) : null;
            Refresh();
            loading = true;
            foreach (var row in rows) Items.Add(row);
            SelectedMember = member is { IsActive: true } ? member : null;
            TransactionDiscount = cart.TransactionDiscount; TransactionDiscountLabel = cart.DiscountLabel;
            _pointsToRedeem = cart.PointsToRedeem;
            _heldCartId = cart.Id; _heldCartRevision = cart.Revision; _heldCartLabel = cart.Label;
            SelectedItem = Items.FirstOrDefault(); CashReceived = 0;
            OnPropertyChanged(nameof(HasItems)); OnPropertyChanged(nameof(HasNoItems)); Recalculate();
            Status = $"Keranjang {cart.Label} dilanjutkan dengan harga dan aturan poin terkini. Periksa jumlah, diskon, member, dan total sebelum bayar.";
            FocusScanRequested?.Invoke();
        }
        catch(Exception ex) { if (loading) ClearCart(); _dialogs.Error(ex.Message, "Lanjutkan keranjang"); }
    }

    private void DiscountItem()
    {
        if (SelectedItem is null) return;
        var input = _dialogs.AskDiscount("Diskon Barang", SelectedItem.Name);
        if (input is null) return;

        var amount = input.IsPercent
            ? Money.Round(SelectedItem.Gross * (decimal)input.Value / 100m)
            : input.Value;
        SelectedItem.DiscountAmount = amount;
        Status = $"Diskon \"{SelectedItem.Name}\" diterapkan.";
    }

    private void DiscountTransaction()
    {
        var input = _dialogs.AskDiscount("Diskon Transaksi", "Seluruh transaksi");
        if (input is null) return;

        var baseAmount = Items.Sum(i => i.LineTotal);
        var amount = input.IsPercent
            ? Money.Round(baseAmount * (decimal)input.Value / 100m)
            : input.Value;
        TransactionDiscount = Math.Min(amount, baseAmount);
        TransactionDiscountLabel = input.IsPercent
            ? $"Diskon {input.Value:N0}%"
            : $"Diskon {Money.Format(amount)}";
        Recalculate();
    }

    private void ClearTransactionDiscount()
    {
        TransactionDiscount = 0;
        TransactionDiscountLabel = "";
        Recalculate();
    }
}
