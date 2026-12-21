using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class CartItem : ObservableObject
{
    private readonly CashierViewModel _owner;
    private long _qty;
    private long _discountAmount;

    private readonly long? _scaleGrams;

    public CartItem(Product product, CashierViewModel owner, long? fixedUnitPrice = null, long? qty = null, long? scaleGrams = null)
    {
        _scaleGrams = scaleGrams;
        Product = product;
        _owner = owner;
        _fixedUnitPrice = fixedUnitPrice;
        _effectivePrice = fixedUnitPrice;
        _qty = qty ?? 1;
    }

    public Product Product { get; }
    public string Name => Product.Name;
    public string Barcode => string.IsNullOrEmpty(Product.SaleUnit?.Barcode) ? Product.Barcode : Product.SaleUnit.Barcode;
    public string Unit => _scaleGrams.HasValue ? $"{_scaleGrams.Value:N0} g" : Product.SaleUnit?.Name ?? Product.Unit;
    public long UnitFactor => _scaleGrams ?? Product.SaleUnit?.Factor ?? 1;
    private long? _effectivePrice;
    public long UnitPrice => _effectivePrice ?? (Product.SaleUnit?.SellPrice ?? Product.SellPrice);
    private readonly long? _fixedUnitPrice;
    public bool IsScalePrice => _fixedUnitPrice.HasValue;
    internal HeldCartLine ToLine() => new(Product.Id, Product.SaleUnit?.Id, Qty, DiscountAmount, _fixedUnitPrice, _scaleGrams);
    public void RefreshPrice(bool member)
    {
        if (_fixedUnitPrice.HasValue)
            _effectivePrice = _fixedUnitPrice;
        else
            _effectivePrice = RetailPricing.Price(Product.Id, Product.SaleUnit?.Id, Qty, member, Product.SaleUnit?.SellPrice ?? Product.SellPrice);
        _discountAmount = Math.Min(_discountAmount, Gross);
        OnPropertyChanged(nameof(UnitPrice)); OnPropertyChanged(nameof(Gross)); OnPropertyChanged(nameof(LineTotal));
        OnPropertyChanged(nameof(DiscountAmount)); OnPropertyChanged(nameof(DiscountLabel));
    }
    public long Stock => Available(Product) / UnitFactor;
    /// <summary>Stok yang boleh dijual; jasa tidak dibatasi.</summary>
    internal static long Available(Product product) => product.IsStockless ? long.MaxValue : product.Stock;

    public long Qty
    {
        get => _qty;
        set
        {
            if (value < 1) throw new InvalidOperationException("Jumlah harus lebih dari nol.");
            var clamped = value;
            _ = checked(clamped * UnitFactor);
            _ = checked(clamped * UnitPrice);
            if (!Set(ref _qty, clamped)) return;
            if (_discountAmount > Gross)
            {
                _discountAmount = Gross;
                OnPropertyChanged(nameof(DiscountAmount));
                OnPropertyChanged(nameof(DiscountLabel));
            }
            OnPropertyChanged(nameof(Gross));
            OnPropertyChanged(nameof(LineTotal));
            _owner.Recalculate();
        }
    }

    public long Gross => UnitPrice * Qty;

    public long DiscountAmount
    {
        get => _discountAmount;
        set
        {
            var clamped = Math.Clamp(value, 0, Gross);
            if (!Set(ref _discountAmount, clamped)) return;
            OnPropertyChanged(nameof(LineTotal));
            OnPropertyChanged(nameof(DiscountLabel));
            _owner.Recalculate();
        }
    }

    public long LineTotal => Gross - DiscountAmount;

    public string DiscountLabel => DiscountAmount > 0 ? "-" + Money.FormatShort(DiscountAmount) : "";

    public void Increment()
    {
        if (Qty < Stock) Qty++;
    }

    public void Decrement()
    {
        if (Qty > 1) Qty--;
    }
}
