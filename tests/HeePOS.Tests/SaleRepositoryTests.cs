using System;
using HeePOS.Data;
using HeePOS.Models;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SaleRepositoryTests
{
    [Fact]
    public void Rejects_tampered_total_without_mutating_stock()
    {
        var products = new ProductRepository();
        var product = new Product
        {
            Barcode = "TOTAL-VERIFY-" + Guid.NewGuid().ToString("N"),
            Name = "Total verifikasi",
            Stock = 5,
            SellPrice = 1_000,
            CostPrice = 500
        };
        products.Save(product);

        var sale = new Sale
        {
            Subtotal = 1_000,
            Total = 900,
            PaidAmount = 1_000,
            PaymentMethod = "QRIS",
            Items =
            [
                new SaleItem
                {
                    ProductId = product.Id,
                    Barcode = product.Barcode,
                    Name = product.Name,
                    Qty = 1,
                    UnitPrice = 1_000,
                    UnitCost = 500,
                    LineTotal = 1_000
                }
            ]
        };

        var error = Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(sale));
        Assert.Contains("Total transaksi", error.Message);
        Assert.Equal(5, products.GetById(product.Id)!.Stock);
    }
}
