using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class AuthorizationTests
{
    [Fact]
    public void Cashier_cannot_mutate_owner_only_data()
    {
        try
        {
            var owner = new OperatorAccount(0, "owner", "Pemilik Uji", "Pemilik", true);
            OperatorSession.Save(owner, "password123");

            OperatorSession.Logout();
            Assert.True(OperatorSession.Login("owner", "password123"));

            var cashier = new OperatorAccount(0, "cashier", "Kasir Uji", "Kasir", true);
            OperatorSession.Save(cashier, "password123");

            OperatorSession.Logout();
            Assert.True(OperatorSession.Login("cashier", "password123"));
            Assert.False(OperatorSession.IsOwner);

            Assert.Throws<InvalidOperationException>(() => new ProductRepository().Save(new Product
            {
                Barcode = "AUTH-DENIED",
                Name = "Ditolak",
                SellPrice = 1_000
            }));
            Assert.Throws<InvalidOperationException>(() => new SupplierRepository().Save(new Supplier
            {
                Name = "Pemasok Ditolak"
            }));
            Assert.Throws<InvalidOperationException>(() => new SettingsRepository().StoreName = "Toko Ditolak");

            OperatorSession.Logout();
            Assert.True(OperatorSession.Login("owner", "password123"));
            var allowed = new Product
            {
                Barcode = "AUTH-ALLOWED",
                Name = "Diizinkan",
                SellPrice = 1_000
            };
            new ProductRepository().Save(allowed);
            Assert.True(allowed.Id > 0);
        }
        finally
        {
            OperatorSession.Logout();
            using var conn = Db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM operators";
            cmd.ExecuteNonQuery();
        }
    }
}
