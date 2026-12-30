using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SyncAndReportTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static Product NewProduct(string name, long sell = 10_000, long cost = 5_000, long stock = 10)
    {
        var product = new Product { Barcode = Unique("B"), Name = name, SellPrice = sell, CostPrice = cost, Stock = stock };
        new ProductRepository().Save(product);
        return product;
    }

    [Fact]
    public void Bundle_promo_calculates_buy_x_get_y_and_validates_sale()
    {
        var buy = NewProduct("Promo beli", 10_000, 4_000);
        var free = NewProduct("Promo gratis", 5_000, 2_000);
        var freeSame = NewProduct("Promo same", 8_000, 3_000);
        var repo = new BundlePromoRepository();
        repo.Save(new BundlePromo
        {
            Name = "Beli 2 gratis 1", BuyProductId = buy.Id, BuyQty = 2,
            FreeProductId = free.Id, FreeQty = 1, DiscountPercent = 100, EndsAt = DateTime.Today.AddDays(5)
        });
        repo.Save(new BundlePromo
        {
            Name = "Beli 2 gratis 1 sama", BuyProductId = freeSame.Id, BuyQty = 2,
            FreeProductId = freeSame.Id, FreeQty = 1, DiscountPercent = 100, EndsAt = DateTime.Today.AddDays(5)
        });
        var calc = repo.CalculateForCart([
            new PromoLine(buy.Id, 4, 10_000), new PromoLine(free.Id, 2, 5_000),
            new PromoLine(freeSame.Id, 3, 8_000)
        ]);
        Assert.Equal(5_000 * 2 + 8_000, calc.Discount);
        Assert.Contains("Beli 2 gratis 1", calc.Label);
        Assert.Equal(0, repo.CalculateForCart([new PromoLine(freeSame.Id, 2, 8_000)]).Discount);

        var sale = new Sale
        {
            Subtotal = 25_000, PromoDiscount = 5_000, PromoLabel = "Beli 2 gratis 1 x1",
            Total = 20_000, PaidAmount = 20_000, PaymentMethod = "QRIS",
            Items =
            [
                new SaleItem { ProductId = buy.Id, Barcode = buy.Barcode, Name = buy.Name, Qty = 2, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 20_000, UnitName = buy.Unit },
                new SaleItem { ProductId = free.Id, Barcode = free.Barcode, Name = free.Name, Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000, UnitName = free.Unit }
            ]
        };
        var created = new SaleRepository().CreateSale(sale);
        Assert.Equal(5_000, created.PromoDiscount);
        Assert.Equal(20_000, created.Total);

        var tampered = new Sale
        {
            Subtotal = 25_000, PromoDiscount = 0, Total = 25_000, PaidAmount = 25_000, PaymentMethod = "QRIS",
            Items =
            [
                new SaleItem { ProductId = buy.Id, Barcode = buy.Barcode, Name = buy.Name, Qty = 2, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 20_000, UnitName = buy.Unit },
                new SaleItem { ProductId = free.Id, Barcode = free.Barcode, Name = free.Name, Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000, UnitName = free.Unit }
            ]
        };
        var stockBefore = new ProductRepository().GetById(buy.Id)!.Stock;
        Assert.Throws<InvalidOperationException>(() => new SaleRepository().CreateSale(tampered));
        Assert.Equal(stockBefore, new ProductRepository().GetById(buy.Id)!.Stock);
    }

    [Fact]
    public void Terminal_outbox_queues_shifts_products_and_transfers()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var cash = new CashDrawerRepository();
        if (cash.GetOpenShift() is { } open) cash.Close(open.Id, 0, "bersihkan uji outbox");
        try
        {
            settings.SetMany([("sync.mode", "terminal")]);
            var product = NewProduct("Outbox produk", 9_000, 4_000, 5);
            var warehouse = new StockLocationRepository().SaveLocation(new StockLocation { Code = Unique("WH"), Name = "Gudang Outbox", Kind = "gudang" });
            var main = new StockLocationRepository().GetLocations().Single(l => l.IsDefault);
            new StockLocationRepository().Transfer(product.Id, main.Id, warehouse.Id, 2, "uji outbox");
            var shift = cash.Open(100_000, "Kasir Outbox", "uji shift");
            cash.AddMovement(shift.Id, "in", 5_000, "tambah");
            cash.Close(shift.Id, 105_000, "tutup uji");
            var pending = new SyncRepository().GetPendingOutbox(500);
            Assert.Contains(pending, p => p.Entity == "product" && p.EntityUuid.Length > 0);
            Assert.Contains(pending, p => p.Entity == "stock_transfer" && p.EntityUuid.Length > 0);
            Assert.Contains(pending, p => p.Entity == "shift" && p.EntityUuid.Length > 0);
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode)]);
        }
    }

    [Fact]
    public void Lan_host_applies_shift_product_transfer_and_sale_idempotently()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var product = NewProduct("Produk sync lanjutan", 10_000, 4_000, 10);
        var warehouse = new StockLocationRepository().SaveLocation(new StockLocation { Code = Unique("WH"), Name = "Gudang Sync", Kind = "gudang" });
        var main = new StockLocationRepository().GetLocations().Single(l => l.IsDefault);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Lanjutan")], "uji lanjutan");
            host.Start(settings, port);
            var deviceId = Guid.NewGuid().ToString("D");
            var shiftUuid = Guid.NewGuid().ToString("D");
            var transferUuid = Guid.NewGuid().ToString("D");
            var saleUuid = Guid.NewGuid().ToString("D");
            string productSyncUuid;
            using (var conn = Db.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT sync_uuid FROM products WHERE id=$id";
                cmd.AddParam("$id", product.Id);
                productSyncUuid = cmd.ExecuteScalar() as string ?? "";
            }
            var request = new LanRequest
            {
                Type = "sync", DeviceId = deviceId, DeviceName = "Terminal Lanjutan",
                Shifts =
                [
                    new LanShiftDto
                    {
                        SyncUuid = shiftUuid, OpenedAt = DateTime.Now.AddHours(-2), OpenedBy = "Kasir Shift LAN",
                        OpeningCash = 100_000, ClosedAt = DateTime.Now.AddHours(-1), ClosedBy = "Kasir Shift LAN",
                        ClosingCash = 110_000, ExpectedCash = 110_000, Difference = 0, Status = "Closed", Note = "uji",
                        Movements =
                        [
                            new LanShiftMovementDto { Type = "in", Amount = 5_000, Note = "masuk", CreatedAt = DateTime.Now.AddHours(-1.5) },
                            new LanShiftMovementDto { Type = "sale", Amount = 5_000, Note = "jual", CreatedAt = DateTime.Now.AddHours(-1.2) }
                        ],
                        Counts =
                        [
                            new LanShiftCountDto { Kind = "close", DenominationsJson = "{\"100000\":1}", Total = 110_000,
                                Expected = 110_000, Difference = 0, Blind = true, CountedBy = "Kasir Shift LAN", CreatedAt = DateTime.Now.AddHours(-1) }
                        ]
                    }
                ],
                Products =
                [
                    new LanProductDto
                    {
                        Barcode = product.Barcode, Name = "Produk Sync Harga Baru", Category = product.Category,
                        Unit = product.Unit, CostPrice = 4_000, SellPrice = 15_000, Stock = 0, MinStock = 1,
                        IsActive = true, UpdatedAt = Db.Iso(DateTime.Now.AddMinutes(5)), SyncUuid = productSyncUuid
                    }
                ],
                Transfers =
                [
                    new LanTransferDto
                    {
                        SyncUuid = transferUuid, Number = "TRF-LAN-1", ProductBarcode = product.Barcode,
                        FromLocationCode = main.Code, ToLocationCode = warehouse.Code, Qty = 3, UnitCost = 4_000,
                        Note = "transfer terminal", OperatorName = "Kasir Shift LAN", CreatedAt = DateTime.Now.AddMinutes(-10)
                    }
                ],
                Sales =
                [
                    new LanSaleDto
                    {
                        SyncUuid = saleUuid, Number = "INV-LANJUT-" + Guid.NewGuid().ToString("N")[..6],
                        CreatedAt = DateTime.Now.AddMinutes(-5), Subtotal = 15_000, Total = 15_000, PaidAmount = 15_000,
                        PaymentMethod = "QRIS", ShiftSyncUuid = shiftUuid, OperatorName = "Kasir Shift LAN",
                        Items = [new LanSaleItemDto
                        {
                            Barcode = product.Barcode, Name = product.Name, Qty = 1, UnitPrice = 15_000,
                            UnitCost = 4_000, LineTotal = 15_000, UnitName = product.Unit, UnitFactor = 1
                        }],
                        Payments = [new LanPaymentDto { Method = "QRIS", Amount = 15_000 }]
                    }
                ]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(response.Ok, response.Error);
            Assert.Contains(shiftUuid, response.AcceptedShiftUuids);
            Assert.Contains(transferUuid, response.AcceptedTransferUuids);
            Assert.Contains(saleUuid, response.AcceptedSaleUuids);
            Assert.Equal(productSyncUuid, response.AcceptedProductUuids.Single());

            var updated = new ProductRepository().GetById(product.Id)!;
            Assert.Equal(15_000, updated.SellPrice);
            Assert.Equal("Produk Sync Harga Baru", updated.Name);
            Assert.Equal(6, updated.Stock); // 10 - 3 transfer - 1 penjualan
            var warehouseStock = new StockLocationRepository().GetProductStock(product.Id).Single(s => s.LocationId == warehouse.Id).Stock;
            Assert.Equal(3, warehouseStock);
            using (var conn = Db.Open())
            {
                long remoteShiftId;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT id,status,origin_device_id,closing_cash FROM cash_shifts WHERE sync_uuid=$u";
                    cmd.AddParam("$u", shiftUuid);
                    using var r = cmd.ExecuteReader();
                    Assert.True(r.Read());
                    Assert.Equal("Closed", r.GetString(1));
                    Assert.Equal(deviceId, r.GetString(2));
                    Assert.Equal(110_000, r.GetInt64(3));
                    remoteShiftId = r.GetInt64(0);
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT shift_id FROM sales WHERE sync_uuid=$u";
                    cmd.AddParam("$u", saleUuid);
                    Assert.Equal(remoteShiftId, Convert.ToInt64(cmd.ExecuteScalar()));
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM cash_movements WHERE shift_id=$id";
                    cmd.AddParam("$id", remoteShiftId);
                    Assert.Equal(2L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM cash_counts WHERE shift_id=$id";
                    cmd.AddParam("$id", remoteShiftId);
                    Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
            }

            request.Token = response.Token;
            var duplicate = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(duplicate.Ok, duplicate.Error);
            Assert.Equal(6, new ProductRepository().GetById(product.Id)!.Stock);
            Assert.Equal(3, new StockLocationRepository().GetProductStock(product.Id).Single(s => s.LocationId == warehouse.Id).Stock);
            using (var conn = Db.Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
                    cmd.AddParam("$u", saleUuid);
                    Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM cash_movements WHERE shift_id=(SELECT id FROM cash_shifts WHERE sync_uuid=$u)";
                    cmd.AddParam("$u", shiftUuid);
                    Assert.Equal(2L, Convert.ToInt64(cmd.ExecuteScalar()));
                }
            }
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji lanjutan");
        }
    }

    [Fact]
    public void Remote_open_shift_does_not_block_local_open_shift()
    {
        var cash = new CashDrawerRepository();
        if (cash.GetOpenShift() is { } existing) cash.Close(existing.Id, 0, "bersihkan uji");
        var local = cash.Open(50_000, "Lokal", "uji");
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO cash_shifts(opened_at,opened_by,opening_cash,status,sync_uuid,origin_device_id)
                VALUES($now,'Remote',100000,'Open',$uuid,'device-remote')
                """;
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.AddParam("$uuid", Guid.NewGuid().ToString("D"));
            cmd.ExecuteNonQuery();
        }
        Assert.Equal(local.Id, cash.GetOpenShift()!.Id);
        cash.Close(local.Id, 50_000, "selesai");
        using var conn2 = Db.Open();
        using var clean = conn2.CreateCommand();
        clean.CommandText = "UPDATE cash_shifts SET status='Closed', closed_at=$now WHERE origin_device_id='device-remote' AND status='Open'";
        clean.AddParam("$now", Db.Iso(DateTime.Now));
        clean.ExecuteNonQuery();
    }

    [Fact]
    public void Dashboard_server_serves_html_and_json_only_with_pair_code()
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
        var oldDashboardToken = settings.DashboardToken;
        var oldStore = settings.StoreName;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var code = Unique("DASH");
        using var server = new LanDashboardServer();
        try
        {
            settings.SetMany([("sync.pair_code", code), ("store.name", "Toko Dasbor Uji")], "uji dasbor");
            server.Start(settings, port);
            var token = LanSyncService.EnsureDashboardToken(settings);
            Assert.NotEqual(code, token);
            Assert.True(token.Length >= 16);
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
            var html = Get("/?code=" + token);
            Assert.Contains("200 OK", html);
            Assert.Contains("Toko Dasbor Uji", html);
            Assert.Contains("Penjualan hari ini", html);
            Assert.Contains("X-Frame-Options: DENY", html);
            Assert.Contains("Content-Security-Policy:", html);
            var pairDenied = Get("/?code=" + code);
            Assert.Contains("401 Unauthorized", pairDenied);
            var denied = Get("/?code=SALAH");
            Assert.Contains("401 Unauthorized", denied);
            var json = Get("/api/summary?code=" + token);
            Assert.Contains("200 OK", json);
            Assert.Contains("\"store\":\"Toko Dasbor Uji\"", json);
            string throttled = "";
            for (var i = 0; i < 6; i++) throttled = Get("/?code=SALAH" + i);
            Assert.Contains("429 Too Many Requests", throttled);
            Assert.Contains("Retry-After:", throttled);
            Assert.Contains("Content-Security-Policy:", throttled);
        }
        finally
        {
            server.Stop();
            settings.SetMany([("sync.pair_code", oldCode), ("dashboard.token", oldDashboardToken), ("store.name", oldStore)], "selesai uji dasbor");
        }
    }

    [Fact]
    public void Delta_sync_package_only_exports_recent_records()
    {
        var product = NewProduct("Produk delta", 7_000, 3_000, 2);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-delta-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new SyncPackageService();
            var recent = service.Export(Path.Combine(temp, "recent.heeposync"), DateTime.Now.AddDays(-1));
            var future = service.Export(Path.Combine(temp, "future.heeposync"), DateTime.Now.AddDays(1));
            Assert.True(recent.Products >= 1);
            Assert.Equal(0, future.Products);
            Assert.True(BackupCrypto.IsEncrypted(Path.Combine(temp, "future.heeposync")));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Catalog_template_imports_products_and_units_and_sales_history_exports_excel()
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-catalog-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var path = Path.Combine(temp, "katalog.xlsx");
            LocalDataExchangeService.WriteCatalogTemplate(path);
            var barcode = Unique("KAT");
            using (var wb = new ClosedXML.Excel.XLWorkbook(path))
            {
                var produk = wb.Worksheet("Produk");
                produk.Cell(2, 1).Value = barcode;
                produk.Cell(2, 2).Value = "Katalog Baru";
                produk.Cell(2, 4).Value = "pcs";
                produk.Cell(2, 5).Value = 3000;
                produk.Cell(2, 6).Value = 5000;
                produk.Cell(2, 7).Value = 10;
                var satuan = wb.Worksheet("Satuan");
                satuan.Cell(2, 1).Value = barcode;
                satuan.Cell(2, 2).Value = "dus";
                satuan.Cell(2, 3).Value = "DUS" + barcode;
                satuan.Cell(2, 4).Value = 12;
                satuan.Cell(2, 5).Value = 60000;
                wb.Save();
            }
            var result = new LocalDataExchangeService().ImportCatalog(path);
            Assert.Equal(2, result.Added);
            var imported = new ProductRepository().GetByBarcode(barcode);
            Assert.NotNull(imported);
            Assert.Contains(new ProductUnitRepository().GetAll(imported!.Id), u => u.Name == "dus" && u.Factor == 12);

            var sale = new Sale
            {
                Subtotal = 5_000, Total = 5_000, PaidAmount = 5_000, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = imported.Id, Barcode = imported.Barcode, Name = imported.Name, Qty = 1, UnitPrice = 5_000, UnitCost = 3_000, LineTotal = 5_000, UnitName = imported.Unit }]
            };
            new SaleRepository().CreateSale(sale);
            var history = Path.Combine(temp, "riwayat.xlsx");
            new LocalDataExchangeService().ExportSalesHistory(history, DateTime.Today, DateTime.Today);
            using var check = new ClosedXML.Excel.XLWorkbook(history);
            Assert.True(check.Worksheets.Contains("Penjualan"));
            Assert.True(check.Worksheets.Contains("Item"));
            Assert.True(check.Worksheets.Contains("Pembayaran"));
            Assert.True(check.Worksheet("Penjualan").LastRowUsed()!.RowNumber() >= 2);
            Assert.True(check.Worksheet("Item").LastRowUsed()!.RowNumber() >= 2);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Location_kind_and_valuation_report_show_gudang_and_variance()
    {
        var repo = new StockLocationRepository();
        var warehouse = repo.SaveLocation(new StockLocation { Code = Unique("GD"), Name = "Gudang Nilai", Kind = "gudang" });
        Assert.Equal("gudang", warehouse.Kind);
        var name = warehouse.Name;
        var product = NewProduct("Produk nilai gudang", 12_000, 5_000, 10);
        var main = repo.GetLocations().Single(l => l.IsDefault);
        repo.Transfer(product.Id, main.Id, warehouse.Id, 4, "uji nilai");
        var report = repo.GetValuationReport();
        var row = report.Single(r => r.LocationId == warehouse.Id);
        Assert.Equal("gudang", row.Kind);
        Assert.Equal(4, row.TotalQty);
        Assert.Equal(20_000, row.TotalValue);
        Assert.Equal(4, row.NetTransferQty);
        Assert.Equal(0, row.VarianceQty);
        var mainRow = report.Single(r => r.LocationId == main.Id);
        Assert.Equal(0, mainRow.VarianceQty);
        Assert.Contains(report, r => r.Name == name && r.Label.Contains("gudang"));
    }
}
