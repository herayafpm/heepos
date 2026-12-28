using System.IO;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using HeePOS.Views;

namespace SmokeTest;

internal static partial class Program
{
    private static void TestLocalFeatures(SettingsRepository settings, string temp)
    {
        var unique = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var products = new ProductRepository();
        var sales = new SaleRepository();

        // Voucher, gift card, dan tier dalam satu alur checkout.
        var product = new Product { Barcode = "LOCAL-" + unique, Name = "Produk lokal " + unique, SellPrice = 100_000, CostPrice = 50_000, Stock = 10 };
        products.Save(product);
        var voucherCode = "VOU" + unique;
        var voucherRepo = new VoucherRepository();
        voucherRepo.Save(new Voucher
        {
            Code = voucherCode, Name = "Promo lokal", Kind = "percent", Value = 10,
            MinPurchase = 50_000, MaxDiscount = 15_000, EndsAt = DateTime.Today.AddDays(7)
        });
        Check("Voucher persen dibatasi maksimal diskon", voucherRepo.Quote(voucherCode, 200_000, null)!.Discount == 15_000);
        var giftRepo = new GiftCardRepository();
        var giftCode = "GC" + unique;
        giftRepo.Create(giftCode, 100_000);
        var sale = new Sale
        {
            Subtotal = 100_000, VoucherCode = voucherCode, VoucherDiscount = 10_000, Total = 90_000,
            PaidAmount = 90_000, PaymentMethod = "Gift Card", GiftCardCode = giftCode,
            Payments = [new SalePayment { Method = "Gift Card", Amount = 90_000 }],
            Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000, UnitName = product.Unit }]
        };
        sales.CreateSale(sale);
        Check("Checkout memakai voucher dan gift card", sale.VoucherDiscount == 10_000 && sale.GiftCardAmount == 90_000 &&
            voucherRepo.GetByCode(voucherCode)!.UsedCount == 1 && giftRepo.GetByCode(giftCode)!.Balance == 10_000,
            $"voucher={voucherRepo.GetByCode(voucherCode)!.UsedCount} saldo={giftRepo.GetByCode(giftCode)!.Balance}");
        var member = new Member { Name = "Member Tier " + unique, TotalSpend = 5_000_000 };
        new MemberRepository().Save(member);
        var tier = MemberTierRepository.ResolveForMember(member.Id);
        Check("Tier member dihitung dari total belanja", tier.Name == "Gold" && tier.DiscountPercent == 5 && tier.PointMultiplier == 12);
        var tierSale = new Sale
        {
            Subtotal = 100_000, MemberId = member.Id, MemberName = member.Name, TierDiscount = 5_000,
            Total = 95_000, PaidAmount = 95_000, PaymentMethod = "QRIS",
            Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000, UnitName = product.Unit }]
        };
        sales.CreateSale(tierSale);
        Check("Checkout member memakai diskon tier", tierSale.TierDiscount == 5_000 && tierSale.Total == 95_000);
        var uiProduct = new Product { Barcode = "CASH-" + unique, Name = "Produk kasir " + unique, SellPrice = 100_000, CostPrice = 40_000, Stock = 5 };
        products.Save(uiProduct);
        var uiVoucherCode = "CUI" + unique;
        voucherRepo.Save(new Voucher { Code = uiVoucherCode, Name = "Voucher kasir", Kind = "percent", Value = 20, EndsAt = DateTime.Today.AddDays(2) });
        var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
        var cashier = new CashierViewModel(products, sales, settings, dialogs, new MemberRepository(), new CashDrawerRepository());
        cashier.AddProduct(uiProduct);
        cashier.VoucherCode = uiVoucherCode;
        Check("Kasir menghitung voucher di ringkasan", cashier.VoucherDiscount == 20_000 && cashier.Total == 80_000,
            $"diskon={cashier.VoucherDiscount} total={cashier.Total}");

        // Multi-lokasi dan pemasok produk.
        var locations = new StockLocationRepository();
        var warehouse = locations.SaveLocation(new StockLocation { Code = "GD" + unique, Name = "Gudang " + unique });
        var main = locations.GetLocations().Single(l => l.IsDefault);
        var moved = locations.Transfer(product.Id, main.Id, warehouse.Id, 3, "uji transfer");
        Check("Transfer stok mengurangi lokasi asal dan menambah tujuan",
            products.GetById(product.Id)!.Stock == 5 &&
            locations.GetProductStock(product.Id).Single(s => s.LocationId == warehouse.Id).Stock == 3 &&
            moved.Number.StartsWith("TRF-"), $"stok={products.GetById(product.Id)!.Stock} nomor={moved.Number}");
        var suppliers = new SupplierRepository();
        var supplier = new Supplier { Name = "Pemasok Lokal " + unique };
        suppliers.Save(supplier);
        var mappings = new SupplierProductRepository();
        mappings.Save(product.Id, supplier.Id, "SKU-" + unique, 4_800, 2, true, "utama");
        var mapped = mappings.GetForProduct(product.Id).Single(m => m.SupplierId == supplier.Id);
        Check("Pemasok produk dan perbandingan harga tersimpan", mapped.Preferred && mapped.LastCost == 4_800);

        // Markdown kedaluwarsa batch.
        var expiryProduct = new Product { Barcode = "EXP-" + unique, Name = "Expired " + unique, SellPrice = 20_000, CostPrice = 10_000, Stock = 0, TrackExpiry = true };
        products.Save(expiryProduct);
        products.StockIn(expiryProduct.Id, 4, 10_000, "Pemasok", DateTime.Today.AddDays(1), "uji kedaluwarsa");
        var expiry = new ExpiryMarkdownService();
        var alert = expiry.GetAlerts(10).SingleOrDefault(a => a.ProductId == expiryProduct.Id);
        Check("Peringatan kedaluwarsa menyarankan markdown", alert is not null && alert.DiscountPercent == 25 && alert.SuggestedPrice == 15_000);
        expiry.ApplyDue();
        Check("Markdown kedaluwarsa menjadi harga kasir", RetailPricing.Price(expiryProduct.Id, null, 1, false, 20_000) == 15_000);

        // Kas: hitung buta, serah terima, laporan operator.
        var cash = new CashDrawerRepository();
        if (cash.GetOpenShift() is { } oldShift) cash.Close(oldShift.Id, 0, "bersihkan uji lokal");
        var countService = new CashCountService();
        var shift = cash.Open(100_000, "Kasir Lokal A", "uji lokal");
        cash.AddMovement(shift.Id, "in", 50_000, "tambah");
        var closed = countService.CloseBlind(shift.Id, new Dictionary<long, long> { [100_000] = 1, [50_000] = 1 }, "hitung buta");
        Check("Tutup kas buta menyimpan hitungan dan selisih", closed.Difference == 0 && closed.ClosingCash == 150_000 &&
            countService.GetCounts(shift.Id).Single().Blind);
        var active = cash.Open(200_000, "Kasir Lokal A", "serah terima");
        var next = countService.Handover(active.Id, "Kasir Lokal B", new Dictionary<long, long> { [100_000] = 2 }, "ganti");
        Check("Serah terima shift membuka shift operator penerima", next.OpenedBy == "Kasir Lokal B" && next.OpeningCash == 200_000 &&
            cash.GetShift(active.Id)!.HandoverTo == "Kasir Lokal B");
        var summary = countService.GetOperatorDiscrepancies(DateTime.Today, DateTime.Today);
        Check("Laporan selisih kas per operator tersedia", summary.Any(s => s.OperatorName == "Kasir Lokal A"));
        cash.Close(next.Id, 200_000, "selesai uji lokal");

        // Struk digital.
        var text = DigitalReceiptService.ReceiptText(sale);
        Check("Struk digital memuat voucher dan tautan", text.Contains("Voucher " + voucherCode) &&
            DigitalReceiptService.WhatsAppUrl("08123456789", sale).StartsWith("https://wa.me/628123456789?text=") &&
            DigitalReceiptService.MailtoUrl("uji@example.com", sale).StartsWith("mailto:"));

        // Impor Excel member dan ekspor CSV.
        var dataDir = Path.Combine(temp, "local-data-" + unique);
        Directory.CreateDirectory(dataDir);
        var memberFile = Path.Combine(dataDir, "member.xlsx");
        LocalDataExchangeService.WriteMemberTemplate(memberFile);
        using (var wb = new ClosedXML.Excel.XLWorkbook(memberFile))
        {
            var sheet = wb.Worksheet(1);
            sheet.Cell(2, 1).Value = "";
            sheet.Cell(2, 2).Value = "Member Excel " + unique;
            sheet.Cell(2, 3).Value = "0812" + Random.Shared.Next(1000000, 9999999);
            sheet.Cell(2, 7).Value = 100000;
            wb.Save();
        }
        var importedMembers = new LocalDataExchangeService().ImportMembers(memberFile);
        Check("Impor Excel member menambah data", importedMembers.Added == 1 &&
            new MemberRepository().GetAll().Any(m => m.Name == "Member Excel " + unique));
        var csvFolder = Path.Combine(dataDir, "csv");
        var csvFiles = new LocalDataExchangeService().ExportAccountingCsv(csvFolder, DateTime.Today.AddDays(-1), DateTime.Today);
        Check("Ekspor CSV akuntansi membuat lima file", csvFiles.Count == 5 && csvFiles.All(File.Exists));
        var pdfPath = Path.Combine(dataDir, "struk.pdf");
        DigitalReceiptService.SavePdf(sale, settings, pdfPath);
        Check("Struk digital PDF lokal dapat disimpan", File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 500);

        // Paket sinkronisasi terenkripsi.
        var package = Path.Combine(dataDir, "sync.heeposync");
        var summaryPackage = new SyncPackageService().Export(package);
        var productsBefore = products.GetAll(includeInactive: true).Count;
        new SyncPackageService().Import(package);
        Check("Paket sync terenkripsi dan impor idempoten", BackupCrypto.IsEncrypted(package) &&
            summaryPackage.Products >= 1 && products.GetAll(includeInactive: true).Count == productsBefore);

        // Backup multi-tujuan dan salin otomatis.
        var originalFolder = settings.BackupFolder;
        var originalDest = settings.Get(BackupDestinationsService.SettingKey);
        var originalAuto = settings.Get(BackupDestinationsService.AutoCopySettingKey);
        try
        {
            var backupDir = Path.Combine(dataDir, "backup");
            var usbDir = Path.Combine(dataDir, "usb");
            Directory.CreateDirectory(backupDir); Directory.CreateDirectory(usbDir);
            settings.SetMany([("backup.folder", backupDir)]);
            var backup = new BackupService(settings).BackupNow();
            settings.Set(BackupDestinationsService.SettingKey, JsonSerializer.Serialize(new[] { usbDir }));
            var copied = BackupDestinationsService.CopyLatestToAll(settings);
            Check("Backup tersalin ke tujuan tambahan dan terverifikasi", backup.Success && copied.Count == 1 && copied[0].Success);
            settings.Set(BackupDestinationsService.AutoCopySettingKey, true);
            var autoBackup = new BackupService(settings).BackupNow();
            Check("Backup otomatis menyalin ke semua tujuan tambahan",
                autoBackup.Success && autoBackup.Destinations.Count == 1 && autoBackup.Destinations[0].Success,
                autoBackup.Message);
        }
        finally
        {
            settings.SetMany([("backup.folder", originalFolder)]);
            settings.Set(BackupDestinationsService.SettingKey, originalDest);
            settings.Set(BackupDestinationsService.AutoCopySettingKey, originalAuto);
        }

        // Ekspor laporan terjadwal (manual force) ke folder lokal.
        var reportKeys = new[] {
            ScheduledReportExportService.EnabledSetting, ScheduledReportExportService.FolderSetting,
            ScheduledReportExportService.IntervalSetting, ScheduledReportExportService.DaysSetting,
            ScheduledReportExportService.LastUtcSetting, ScheduledReportExportService.LastFolderSetting,
            ScheduledReportExportService.LastFileSetting, ScheduledReportExportService.PdfSetting,
            ScheduledReportExportService.KeepDaysSetting };
        var oldReportValues = reportKeys.ToDictionary(k => k, k => settings.Get(k, ""));
        try
        {
            var reportFolder = Path.Combine(dataDir, "laporan-otomatis");
            Directory.CreateDirectory(reportFolder);
            settings.SetMany([
                (ScheduledReportExportService.EnabledSetting, true),
                (ScheduledReportExportService.FolderSetting, reportFolder),
                (ScheduledReportExportService.IntervalSetting, 1440),
                (ScheduledReportExportService.DaysSetting, 1),
                (ScheduledReportExportService.PdfSetting, true),
                (ScheduledReportExportService.KeepDaysSetting, 30),
                (ScheduledReportExportService.LastUtcSetting, ""),
                (ScheduledReportExportService.LastFolderSetting, ""),
                (ScheduledReportExportService.LastFileSetting, "")
            ], "uji ekspor laporan");
            var reportResult = new ScheduledReportExportService(settings).ExportNow();
            var reportPdf = Path.ChangeExtension(reportResult.FilePath, ".pdf");
            var reportOk = reportResult.Success && File.Exists(reportResult.FilePath) && File.Exists(reportPdf);
            if (reportOk)
            {
                using var reportBook = new ClosedXML.Excel.XLWorkbook(reportResult.FilePath);
                reportOk = reportBook.Worksheets.Contains("Ringkasan") && reportBook.Worksheets.Contains("Harian");
            }
            Check("Ekspor laporan terjadwal membuat workbook Excel dan PDF", reportOk, reportResult.Message);
        }
        finally
        {
            foreach (var key in reportKeys) settings.Set(key, oldReportValues[key]);
        }

        // Fondasi sinkronisasi: device id, change log, outbox terminal.
        Check("Identitas perangkat sinkronisasi tersedia", !string.IsNullOrWhiteSpace(settings.InstallId) &&
            !string.IsNullOrWhiteSpace(new SyncRepository().EnsureDevice("standalone", settings.SyncDeviceName).Id));
        var oldMode = settings.SyncMode;
        try
        {
            settings.SetMany([("sync.mode", "terminal")]);
            var outboxSale = new Sale
            {
                Subtotal = 100_000, Total = 100_000, PaidAmount = 100_000, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 1,
                    UnitPrice = 100_000, UnitCost = 50_000, LineTotal = 100_000, UnitName = product.Unit }]
            };
            sales.CreateSale(outboxSale);
            Check("Penjualan terminal masuk outbox sinkronisasi",
                new SyncRepository().GetPendingOutbox(200).Any(o => o.Entity == "sale" && o.EntityUuid == outboxSale.SyncUuid));
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode)]);
        }

        // Promo bundle / buy X get Y, lokasi gudang, laporan nilai, paket delta, katalog & riwayat penjualan.
        var promoBuy = new Product { Barcode = "PB-" + unique, Name = "Promo Beli " + unique, SellPrice = 10_000, CostPrice = 4_000, Stock = 10 };
        var promoFree = new Product { Barcode = "PF-" + unique, Name = "Promo Gratis " + unique, SellPrice = 5_000, CostPrice = 2_000, Stock = 10 };
        products.Save(promoBuy); products.Save(promoFree);
        var promoRepo = new BundlePromoRepository();
        promoRepo.Save(new BundlePromo { Name = "Beli 2 gratis 1 " + unique, BuyProductId = promoBuy.Id, BuyQty = 2, FreeProductId = promoFree.Id, FreeQty = 1, DiscountPercent = 100, EndsAt = DateTime.Today.AddDays(3) });
        var promoCalc = promoRepo.CalculateForCart([new PromoLine(promoBuy.Id, 2, 10_000), new PromoLine(promoFree.Id, 1, 5_000)]);
        Check("Promo bundle menghitung diskon otomatis", promoCalc.Discount == 5_000 && promoCalc.Label.Contains("gratis"), $"diskon={promoCalc.Discount}");
        var promoOrder = new Sale
        {
            Subtotal = 25_000, PromoDiscount = 5_000, Total = 20_000, PaidAmount = 20_000, PaymentMethod = "QRIS",
            Items = [
                new SaleItem { ProductId = promoBuy.Id, Barcode = promoBuy.Barcode, Name = promoBuy.Name, Qty = 2, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 20_000, UnitName = promoBuy.Unit },
                new SaleItem { ProductId = promoFree.Id, Barcode = promoFree.Barcode, Name = promoFree.Name, Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000, UnitName = promoFree.Unit }
            ]
        };
        sales.CreateSale(promoOrder);
        Check("Promo bundle tersimpan di penjualan", promoOrder.PromoDiscount == 5_000 && promoOrder.Total == 20_000);
        var storeRepo = new StockLocationRepository();
        var hub = storeRepo.SaveLocation(new StockLocation { Code = "HUB" + unique[..4], Name = "Gudang Pusat " + unique, Kind = "gudang" });
        var mainLoc = storeRepo.GetLocations().Single(l => l.IsDefault);
        storeRepo.Transfer(promoBuy.Id, mainLoc.Id, hub.Id, 2, "uji nilai");
        var valuation = storeRepo.GetValuationReport().Single(r => r.LocationId == hub.Id);
        Check("Laporan nilai stok gudang dan selisih tersedia", valuation.Kind == "gudang" && valuation.TotalQty == 2 &&
            valuation.TotalValue == 8_000 && valuation.VarianceQty == 0, valuation.Label);
        var deltaPath = Path.Combine(dataDir, "delta.heeposync");
        var deltaSummary = new SyncPackageService().Export(deltaPath, DateTime.Now.AddDays(1));
        Check("Paket delta masa depan tidak memuat produk", deltaSummary.Products == 0 && BackupCrypto.IsEncrypted(deltaPath));
        var catalogPath = Path.Combine(dataDir, "katalog.xlsx");
        LocalDataExchangeService.WriteCatalogTemplate(catalogPath);
        var catalogBarcode = "KAT-" + unique;
        using (var wb = new ClosedXML.Excel.XLWorkbook(catalogPath))
        {
            var sheet = wb.Worksheet("Produk");
            sheet.Cell(2, 1).Value = catalogBarcode; sheet.Cell(2, 2).Value = "Katalog Smoke " + unique;
            sheet.Cell(2, 4).Value = "pcs"; sheet.Cell(2, 5).Value = 2000; sheet.Cell(2, 6).Value = 3000; sheet.Cell(2, 7).Value = 4;
            var unitSheet = wb.Worksheet("Satuan");
            unitSheet.Cell(2, 1).Value = catalogBarcode; unitSheet.Cell(2, 2).Value = "dus";
            unitSheet.Cell(2, 3).Value = "DS" + catalogBarcode; unitSheet.Cell(2, 4).Value = 6; unitSheet.Cell(2, 5).Value = 18000;
            wb.Save();
        }
        var catalogResult = new LocalDataExchangeService().ImportCatalog(catalogPath);
        var catalogProduct = products.GetByBarcode(catalogBarcode);
        Check("Impor katalog produk dan satuan sekaligus", catalogResult.Added == 2 && catalogProduct is not null &&
            new ProductUnitRepository().GetAll(catalogProduct!.Id).Any(u => u.Name == "dus" && u.Factor == 6));
        var historyPath = Path.Combine(dataDir, "riwayat-penjualan.xlsx");
        new LocalDataExchangeService().ExportSalesHistory(historyPath, DateTime.Today, DateTime.Today);
        using (var history = new ClosedXML.Excel.XLWorkbook(historyPath))
            Check("Ekspor riwayat penjualan Excel memuat tiga sheet", history.Worksheets.Contains("Penjualan") &&
                history.Worksheets.Contains("Item") && history.Worksheets.Contains("Pembayaran") &&
                history.Worksheet("Penjualan").LastRowUsed()!.RowNumber() >= 2);

        // Multi-outlet, jurnal umum, dan outbox master/PO terminal.
        var outletRepo = new OutletRepository();
        var defaultOutlet = outletRepo.GetAll().Single(o => o.IsDefault);
        var branch = outletRepo.Save(new Outlet { Code = "CB" + unique[..6], Name = "Cabang " + unique });
        var oldOutletMode = settings.SyncMode;
        try
        {
            outletRepo.SetCurrent(branch.Id);
            var outletProduct = new Product { Barcode = "OUT-" + unique, Name = "Produk Outlet " + unique, SellPrice = 10_000, CostPrice = 4_000, Stock = 5 };
            products.Save(outletProduct);
            var outletSale = new Sale
            {
                Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = outletProduct.Id, Barcode = outletProduct.Barcode, Name = outletProduct.Name, Qty = 1, UnitPrice = 10_000, UnitCost = 4_000, LineTotal = 10_000, UnitName = outletProduct.Unit }]
            };
            sales.CreateSale(outletSale);
            var outletRow = outletRepo.GetReport(DateTime.Today, DateTime.Today).Single(r => r.OutletId == branch.Id);
            Check("Penjualan dan laporan teratribusi ke outlet aktif", outletSale.OutletId == branch.Id &&
                outletRow.Transactions == 1 && outletRow.NetSales == 10_000, outletRow.Label);
            var journalPath = new LocalDataExchangeService().ExportGeneralLedgerCsv(Path.Combine(dataDir, "jurnal"), DateTime.Today, DateTime.Today);
            long debitTotal = 0, creditTotal = 0;
            foreach (var line in File.ReadLines(journalPath).Skip(1))
            {
                var parts = line.Split(',');
                debitTotal += long.Parse(parts[3]); creditTotal += long.Parse(parts[4]);
            }
            Check("Jurnal umum CSV seimbang (debit = kredit)", File.Exists(journalPath) && debitTotal > 0 && debitTotal == creditTotal,
                $"debit={debitTotal} kredit={creditTotal}");
            var codedJournal = new LocalDataExchangeService().ExportCodedJournalCsv(Path.Combine(dataDir, "jurnal"), DateTime.Today, DateTime.Today);
            Check("Jurnal format import akuntansi berkode akun tersedia", File.Exists(codedJournal) &&
                File.ReadLines(codedJournal).First().Contains("KodeAkun") && File.ReadLines(codedJournal).Any(l => l.Contains("4-1000")));

            settings.SetMany([("sync.mode", "terminal")]);
            var outMember = new Member { Name = "Member Outbox " + unique };
            new MemberRepository().Save(outMember);
            var outVoucher = "OV" + unique;
            voucherRepo.Save(new Voucher { Code = outVoucher, Name = "Voucher outbox", Kind = "nominal", Value = 1000, EndsAt = DateTime.Today.AddDays(1) });
            giftRepo.Create("OG" + unique, 25_000);
            var outSupplier = new Supplier { Name = "Pemasok Outbox " + unique };
            new SupplierRepository().Save(outSupplier);
            var outPo = new PurchaseOrder
            {
                SupplierId = outSupplier.Id, OrderDate = DateTime.Now,
                Items = [new PurchaseOrderItem { ProductId = outletProduct.Id, Barcode = outletProduct.Barcode, Name = outletProduct.Name, Qty = 1, UnitCost = 4_000, UnitName = outletProduct.Unit, UnitFactor = 1 }]
            };
            new PurchaseOrderRepository().Save(outPo);
            var supplierFinance = new SupplierFinanceRepository();
            supplierFinance.AddOpeningInvoice(outSupplier.Id, "INV-OUT-" + unique, DateTime.Today, DateTime.Today, 100_000, "Uji outbox faktur");
            var invoice = supplierFinance.GetInvoices().First(i => i.SupplierId == outSupplier.Id && i.SupplierReference == "INV-OUT-" + unique);
            supplierFinance.Pay(invoice.Id, 40_000, "Transfer", "TRF-OUT-" + unique);
            var outPending = new SyncRepository().GetPendingOutbox(1000);
            Check("Outbox terminal memuat member, voucher, gift card, PO, faktur, dan pembayaran pemasok",
                outPending.Any(p => p.Entity == "member") && outPending.Any(p => p.Entity == "voucher") &&
                outPending.Any(p => p.Entity == "gift_card") && outPending.Any(p => p.Entity == "purchase_order") &&
                outPending.Any(p => p.Entity == "supplier_invoice") && outPending.Any(p => p.Entity == "supplier_payment"));
        }
        finally
        {
            settings.SetMany([("sync.mode", oldOutletMode)]);
            outletRepo.SetCurrent(defaultOutlet.Id);
        }
        var separateOutlet = outletRepo.Save(new Outlet { Code = "DB" + unique[..5], Name = "Outlet DB " + unique });
        var separatePath = OutletDatabaseService.CreateOutletDatabase(separateOutlet);
        var registeredOutlet = outletRepo.GetById(separateOutlet.Id)!;
        var copiedInOutletDb = 0;
        using (Db.UseOutletDatabase(separatePath))
            copiedInOutletDb = new ProductRepository().GetAll(includeInactive: true).Count;
        Check("Host multi-outlet membuat database outlet terpisah dan menyalin master",
            File.Exists(separatePath) && registeredOutlet.HasSeparateDatabase && copiedInOutletDb > 0,
            $"path={registeredOutlet.DbPath} produk={copiedInOutletDb}");
        using (Db.UseOutletDatabase(separatePath))
        {
            var branchProduct = new Product
            {
                Barcode = "SP-" + unique, Name = "Produk Konsolidasi " + unique,
                SellPrice = 10_000, CostPrice = 4_000, Stock = 5
            };
            new ProductRepository().Save(branchProduct);
            var branchSale = new Sale
            {
                Subtotal = 10_000, Total = 10_000, PaidAmount = 10_000, PaymentMethod = "QRIS",
                Items = [new SaleItem { ProductId = branchProduct.Id, Barcode = branchProduct.Barcode,
                    Name = branchProduct.Name, Qty = 1, UnitPrice = 10_000, UnitCost = 4_000,
                    LineTotal = 10_000, UnitName = branchProduct.Unit }]
            };
            new SaleRepository().CreateSale(branchSale);
        }
        var consolidated = new OutletReportService().GetReport(DateTime.Today, DateTime.Today);
        var consolidatedRow = consolidated.Rows.SingleOrDefault(r => r.OutletId == separateOutlet.Id);
        Check("Laporan konsolidasi menggabungkan database outlet terpisah",
            consolidatedRow is { HasError: false, Transactions: 1, NetSales: 10_000, Profit: 6_000 } &&
            consolidated.Rows.Sum(r => r.NetSales) == consolidated.NetSales,
            consolidatedRow?.Label ?? "baris outlet tidak ditemukan");

        // Halaman fitur lokal dapat dibangun tanpa error.
        Check("Halaman fitur lokal tersedia",
            LocalFeaturePages.PromoPage(dialogs) is not null &&
            LocalFeaturePages.StockNetworkPage(dialogs) is not null &&
            LocalFeaturePages.ExpiryPage(dialogs) is not null &&
            LocalFeaturePages.DataExchangePage(settings, dialogs) is not null &&
            LocalFeaturePages.SyncPage(settings, dialogs) is not null);
    }
}
