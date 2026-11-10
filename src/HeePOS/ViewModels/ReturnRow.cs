using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class ReturnRow : ObservableObject
{
    private string _qtyText = "";
    private readonly Sale _sale;

    public ReturnRow(SaleItem item, Sale sale)
    {
        _sale = sale;
        Item = item;
        UnitNet = item.Qty == 0 ? 0 : ReturnSettlement.LineAllocation(sale, item) / item.Qty;
    }

    public SaleItem Item { get; }
    public long UnitNet { get; }
    public string Name => $"{Item.Name} ({Item.UnitName})";
    public long Sold => Item.Qty;
    public long Returnable => Item.ReturnableQty;
    public string UnitPriceText => Money.Format(UnitNet);

    public string QtyText
    {
        get => _qtyText;
        set
        {
            if (!Set(ref _qtyText, value)) return;
            OnPropertyChanged(nameof(Amount));
            OnPropertyChanged(nameof(AmountText));
        }
    }

    public long Qty => long.TryParse(QtyText.Trim(), out var q) ? Math.Clamp(q, 0, Returnable) : 0;
    public long Amount => ReturnSettlement.ItemRefund(_sale, Item, Qty);
    public string AmountText => Money.Format(Amount);
}
