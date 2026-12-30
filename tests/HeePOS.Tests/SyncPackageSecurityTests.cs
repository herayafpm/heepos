using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SyncPackageSecurityTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    [Fact]
    public void Sync_package_round_trip_updates_stockless_plu_member_phone_and_gift_card_ledger()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-syncpkg-roundtrip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var products = new ProductRepository();
        var members = new MemberRepository();
        var cards = new GiftCardRepository();
        try
        {
            var plu = "9" + Random.Shared.NextInt64(100_000_000_000_000_000, 999_999_999_999_999_999);
            var product = new Product
            {
                Barcode = Unique("PKG"), Name = "Produk Paket", Category = "Kategori Paket", Unit = "pcs",
                CostPrice = 1_000, SellPrice = 2_000, Stock = 0, IsStockless = true, ScalePlu = plu
            };
            products.Save(product);
            var phone = "08" + Random.Shared.NextInt64(100_000_000, 999_999_999);
            members.Save(new Member
            {
                Name = "Member Paket " + Unique("M"), Phone = phone,
                Email = "paket@example.com", Address = "Alamat Paket", Note = "Catatan Paket"
            });
            var member = members.GetByCodeOrPhone(phone)!;
            var giftCode = Unique("GIFT");
            var expires = DateTime.Today.AddDays(10);
            var card = cards.Create(giftCode, 50_000, expires);

            var path = Path.Combine(temp, "paket.heeposync");
            new SyncPackageService().Export(path);

            product.Name = "Diubah";
            product.SellPrice = 2_500;
            product.IsStockless = false;
            product.ScalePlu = "";
            products.Save(product);
            var newPhone = "089" + Random.Shared.NextInt64(100_000_000, 999_999_999);
            member.Phone = newPhone;
            member.Email = "ubah@example.com";
            members.Save(member);
            cards.Adjust(giftCode, -20_000, "uji ubah");
            cards.SetActive(card.Id, false);

            new SyncPackageService().Import(path);

            var restoredProduct = products.GetByBarcode(product.Barcode)!;
            Assert.Equal("Produk Paket", restoredProduct.Name);
            Assert.Equal(2_000, restoredProduct.SellPrice);
            Assert.True(restoredProduct.IsStockless);
            Assert.Equal(plu, restoredProduct.ScalePlu);
            var restoredMember = members.GetById(member.Id)!;
            Assert.Equal(phone, restoredMember.Phone);
            Assert.Equal("paket@example.com", restoredMember.Email);
            var restoredCard = cards.GetByCode(giftCode)!;
            Assert.Equal(50_000, restoredCard.Balance);
            Assert.True(restoredCard.Active);
            Assert.Equal(expires.Date, restoredCard.ExpiresAt!.Value.Date);
            Assert.Contains(cards.GetTransactions(restoredCard.Id), t => t.Kind == "adjust" && t.Amount == 20_000);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Sync_package_rejects_negative_values_without_partial_import()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-syncpkg-invalid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var barcode = Unique("BAD");
        try
        {
            var package = new SyncPackageService.Package
            {
                FormatVersion = 1,
                Products =
                [
                    new SyncPackageService.PackageProduct
                    {
                        Barcode = barcode, Name = "Produk Invalid", SellPrice = -1, CostPrice = 1_000
                    }
                ]
            };
            var path = Path.Combine(temp, "invalid.heeposync");
            BackupCrypto.EncryptBytesToFile(JsonSerializer.SerializeToUtf8Bytes(package), path);
            var error = Assert.Throws<InvalidOperationException>(() => new SyncPackageService().Import(path));
            Assert.Contains("tidak valid", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Null(new ProductRepository().GetByBarcode(barcode, includeInactive: true));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Dashboard_rejects_non_central_outlet_without_separate_database_and_does_not_create_one()
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
        var oldToken = settings.DashboardToken;
        var oldTls = settings.DashboardTls;
        var code = Unique("OUT");
        var outlet = new OutletRepository().Save(new Outlet { Code = code, Name = "Outlet Tanpa DB" });
        var defaultCode = new OutletRepository().GetAll().Single(o => o.IsDefault).Code;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new LanDashboardServer();
        try
        {
            settings.SetMany([("sync.pair_code", code), ("dashboard.tls", false)], "uji outlet dasbor");
            server.Start(settings, port);
            var token = LanSyncService.EnsureDashboardToken(settings);
            string Get(string target)
            {
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                using var stream = client.GetStream();
                var req = Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                stream.Write(req);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
            var missing = Get($"/?code={token}&outlet={code}");
            Assert.Contains("404 Not Found", missing);
            Assert.Contains("belum memiliki database terpisah", missing);
            Assert.False(Directory.Exists(Path.Combine(AppPaths.DataDirectory, "outlets", code)));
            var unknown = Get($"/?code={token}&outlet=TIDAKADA");
            Assert.Contains("404 Not Found", unknown);
            var central = Get($"/?code={token}&outlet={defaultCode}");
            Assert.Contains("200 OK", central);
        }
        finally
        {
            server.Stop();
            settings.SetMany([("sync.pair_code", oldCode), ("dashboard.token", oldToken), ("dashboard.tls", oldTls)], "selesai uji outlet dasbor");
        }
        Assert.True(outlet.Id > 0);
    }
}
