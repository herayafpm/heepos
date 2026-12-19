using System;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class InventoryDocumentsTests
{
    [Fact]
    public void Purchase_order_document_lists_lines_totals_and_remaining_quantity()
    {
        var text = InventoryDocuments.PurchaseOrder(new PurchaseOrder
        {
            Number = "PO-20260101-0001",
            Status = "PartiallyReceived",
            SupplierName = "CV Maju",
            OrderDate = new DateTime(2026, 1, 1),
            Total = 150_000,
            Note = "Kirim pagi",
            Items =
            [
                new PurchaseOrderItem { Barcode = "899", Name = "Beras", Qty = 10, ReceivedQty = 4,
                    UnitName = "karung", UnitFactor = 1, UnitCost = 15_000, LineTotal = 150_000 }
            ]
        });
        Assert.Contains("PO-20260101-0001 · Diterima sebagian", text);
        Assert.Contains("CV Maju", text);
        Assert.Contains("899 · Beras", text);
        Assert.Contains("Sisa 6", text);
        Assert.Contains("TOTAL PESANAN: Rp 150.000", text);
        Assert.Contains("Catatan: Kirim pagi", text);
        Assert.Contains("Perkiraan datang: —", text);
    }

    [Fact]
    public void Opname_document_marks_drafts_and_signs_differences()
    {
        var text = InventoryDocuments.StockOpname(new StockOpname
        {
            Number = "SO-20260101-0001",
            Status = "Draft",
            CreatedAt = new DateTime(2026, 1, 1, 8, 0, 0),
            Note = "Gudang",
            TotalDifference = 1,
            Items =
            [
                new StockOpnameItem { Barcode = "1", Name = "A", SystemStock = 5, PhysicalStock = 8, Difference = 3 },
                new StockOpnameItem { Barcode = "2", Name = "B", SystemStock = 4, PhysicalStock = 2, Difference = -2 }
            ]
        });
        Assert.Contains("DRAF — stok belum disesuaikan.", text);
        Assert.Contains("Selisih +3", text);
        Assert.Contains("Selisih -2", text);
        Assert.Contains("Total selisih: +1", text);

        var done = InventoryDocuments.StockOpname(new StockOpname { Number = "SO-2", Status = "Completed" });
        Assert.DoesNotContain("DRAF", done);
        Assert.Contains("Selesai", done);
    }
}
