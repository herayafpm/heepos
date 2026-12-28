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
            Assert.Throws<InvalidOperationException>(() => new MemberRepository().Save(new Member
            {
                Name = "Member Ditolak"
            }));
            Assert.Throws<InvalidOperationException>(() => new CashDrawerRepository().AddMovement(1, "in", 1_000, "Ditolak"));
            Assert.Throws<InvalidOperationException>(() =>
                HeePOS.Services.LoyaltyRules.Save(new SettingsRepository(), 10_000, 100));
            Assert.Throws<InvalidOperationException>(() => new ReportRepository().GetSummary(DateTime.Today, DateTime.Today));
            Assert.Throws<InvalidOperationException>(() => new SupplierFinanceRepository().GetInvoices());
            Assert.Throws<InvalidOperationException>(() => new PriceHistoryRepository().GetPage(1));
            Assert.Throws<InvalidOperationException>(() =>
                new OperationalReportRepository().Load(OperationalReportKind.Stock, DateTime.Today, DateTime.Today));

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
            var member = new Member { Name = "Member Diizinkan" };
            new MemberRepository().Save(member);
            Assert.True(member.Id > 0);
            new SupplierRepository().Save(new Supplier { Name = "Pemasok Diizinkan" });
            var settings = new SettingsRepository();
            settings.StoreName = "Toko Diizinkan";
            Assert.Equal("Toko Diizinkan", settings.StoreName);
            HeePOS.Services.LoyaltyRules.Save(settings, 10_000, 100);
            Assert.NotNull(new ReportRepository().GetSummary(DateTime.Today, DateTime.Today));
            Assert.NotNull(new SupplierFinanceRepository().GetInvoices());
            Assert.NotNull(new PriceHistoryRepository().GetPage(allowed.Id));
            Assert.NotNull(new OperationalReportRepository().Load(OperationalReportKind.Stock, DateTime.Today, DateTime.Today));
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

    [Fact]
    public void Admin_manages_goods_and_cashiers_but_not_owner_matters()
    {
        try
        {
            OperatorSession.Save(new OperatorAccount(0, "adm-owner", "Pemilik Uji", "Pemilik", true), "password123");
            Assert.True(OperatorSession.Login("adm-owner", "password123"));
            var owner = OperatorSession.Current!;
            OperatorSession.Save(new OperatorAccount(0, "adm-admin", "Admin Uji", "Admin", true), "password123");
            Assert.True(OperatorSession.Login("adm-admin", "password123"));
            var admin = OperatorSession.Current!;

            Assert.True(OperatorSession.IsManager);
            Assert.False(OperatorSession.IsOwner);
            new SupplierRepository().Save(new Supplier { Name = "Pemasok Admin" });
            OperatorSession.Save(new OperatorAccount(0, "adm-cashier", "Kasir Uji", "Kasir", true), "password123");
            Assert.Throws<InvalidOperationException>(() =>
                OperatorSession.Save(new OperatorAccount(0, "adm-other", "Admin Lain", "Admin", true), "password123"));
            Assert.Throws<InvalidOperationException>(() => OperatorSession.Save(owner with { Name = "Diubah" }, "password999"));
            Assert.Throws<InvalidOperationException>(() => OperatorSession.Save(admin with { Role = "Kasir" }, ""));
            Assert.Throws<InvalidOperationException>(() =>
                new SettingsRepository().SetMany([("store.name", "Toko Admin")]));

            Assert.True(OperatorSession.Login("adm-cashier", "password123"));
            Assert.False(OperatorSession.IsManager);
            Assert.False(OperatorSession.Approve("adm-cashier", "password123"));
            Assert.True(OperatorSession.Approve("adm-admin", "password123"));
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

    [Fact]
    public void Session_survives_account_management_unless_rights_change()
    {
        try
        {
            OperatorSession.Save(new OperatorAccount(0, "keep-owner", "Pemilik Uji", "Pemilik", true), "password123");
            Assert.False(OperatorSession.RefreshCurrent());
            Assert.True(OperatorSession.Login("keep-owner", "password123"));
            var me = OperatorSession.Current!;

            Assert.True(OperatorSession.RefreshCurrent());
            OperatorSession.Save(me with { Name = "Nama Baru" }, "");
            Assert.True(OperatorSession.RefreshCurrent());
            Assert.Equal("Nama Baru", OperatorSession.Current!.Name);

            Assert.Throws<InvalidOperationException>(() => OperatorSession.Save(me with { Role = "Kasir" }, ""));
            Assert.Throws<InvalidOperationException>(() => OperatorSession.Save(me with { Active = false }, ""));
            Assert.Throws<InvalidOperationException>(() =>
                OperatorSession.Save(new OperatorAccount(0, "keep-second", "Pemilik Dua", "Pemilik", true), "password123"));
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE operators SET active=0";
                cmd.ExecuteNonQuery();
            }
            Assert.False(OperatorSession.RefreshCurrent());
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
