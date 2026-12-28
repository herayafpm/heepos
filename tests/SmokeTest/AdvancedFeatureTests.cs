using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using HeePOS.Views;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Windows;

namespace SmokeTest;

// Cakupan perilaku skema 8-11: keranjang tersimpan, satuan tambahan, aturan harga,
// utang/retur pemasok, refund tertunda, biaya operasional, kerugian stok, saran belanja,
// akun operator, serta kebijakan shift untuk penjualan tunai.
internal static partial class Program
{
    private static bool Rejects(Action action)
    {
        try { action(); return false; } catch (InvalidOperationException) { return true; }
    }

    private static bool RejectsAny(Action action)
    {
        try { action(); return false; } catch { return true; }
    }

    private static void TestAdvancedFeatures(SettingsRepository settings, string temp)
    {
        TestCashRequiresOpenShift();
        TestHeldCarts();
        TestAdditionalUnits();
        TestPriceRules();
        TestSupplierFinance();
        TestExpensesAndLosses();
        TestReorderSuggestions();
        TestUpdateSettingsPersistence(settings);
        TestLocalFeatures(settings, temp);
        TestOpnameBoundedLoad(settings);
        TestRoleBasedNavigation();
        TestStructuredLogs();
        TestOperatorAccounts(settings);
    }

    private static void TestStructuredLogs()
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var product = new Product { Barcode = "LOG-STRUCTURED", Name = "Log terstruktur",
            Stock = 4, SellPrice = 1_000, CostPrice = 500 };
        products.Save(product);
        Sale Make() => new()
        {
            Subtotal = 1_000, Total = 1_000, PaidAmount = 1_000, PaymentMethod = "QRIS",
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name, Qty = 1,
                UnitPrice = 1_000, UnitCost = 500, LineTotal = 1_000 } }
        };

        var sold = sales.CreateSale(Make());
        sales.CreateReturn(sold.Id, new Dictionary<long, long> { [sold.Items[0].Id] = 1 }, true, "Log retur");
        var voided = sales.CreateSale(Make());
        sales.VoidSale(voided.Id, "Log void");
        new BusinessReportRepository().AddExpense("Log uji", 1_000, "Transfer", "LOG-TRF", "Log biaya");

        var log = File.Exists(AppLog.CurrentFile) ? File.ReadAllText(AppLog.CurrentFile) : "";
        Check("Log penjualan terstruktur", log.Contains($"[sale] completed number={sold.Number}"), $"sale log ({log.Length} chars)");
        Check("Log retur terstruktur", log.Contains($"[sale] return number={sold.Number}"), "return log");
        Check("Log void terstruktur", log.Contains($"[sale] void number={voided.Number}"), "void log");
        Check("Log biaya terstruktur", log.Contains("[expense] create category=Log uji"), "expense log");
    }

    private static void TestOpnameBoundedLoad(SettingsRepository settings)
    {
        var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
        var dialog = new StockOpnameDialog(new ProductRepository(), new StockOpnameRepository(), dialogs);
        Check("Opname memuat katalog secara bertahap", dialog.Rows.Count is > 0 and <= 250,
            dialog.Rows.Count.ToString());
        dialog.Close();
    }

    private static void TestRoleBasedNavigation()
    {
        void ClearOperators()
        {
            OperatorSession.Logout();
            using var c = Db.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM operators";
            cmd.ExecuteNonQuery();
        }

        ClearOperators();
        try
        {
            var bootstrap = new MainViewModel(startBackgroundServices: false);
            Check("Pemilik lokal melihat semua halaman",
                bootstrap.VisibleNavItems.Count == bootstrap.NavItems.Count,
                $"{bootstrap.VisibleNavItems.Count}/{bootstrap.NavItems.Count}");
            Check("Sidebar ringkas memakai 3 grup dropdown", bootstrap.VisibleNavRoots.Count == 9 &&
                bootstrap.NavGroups.Count == 3 && bootstrap.NavGroups.All(g => !g.IsExpanded),
                $"roots={bootstrap.VisibleNavRoots.Count} groups={bootstrap.NavGroups.Count}");
            bootstrap.SelectedNav = bootstrap.NavItems.First(n => n.Title == "Produk");
            Check("Memilih menu dalam grup membuka dropdown terkait", bootstrap.NavGroups.Single(g => g.Title == "Inventaris").IsExpanded &&
                bootstrap.NavGroups.Where(g => g.Title != "Inventaris").All(g => !g.IsExpanded) &&
                bootstrap.NavItems.Single(n => n.Title == "Produk").IsSelected);
            bootstrap.SelectedNav = bootstrap.NavItems.First(n => n.Title == "Beranda");
            Check("Memilih menu utama menutup semua grup", bootstrap.NavGroups.All(g => !g.IsExpanded));

            bootstrap.SelectedNav = bootstrap.NavItems.First(n => n.Title == "Kasir");
            Check("Mode Kasir aktif tanpa sidebar", bootstrap.IsCashierActive && !bootstrap.IsSidebarVisible);
            var shell = new HeePOS.MainWindow { DataContext = bootstrap };
            var sidebarColumn = (System.Windows.Controls.ColumnDefinition)shell.FindName("SidebarColumn");
            Check("Shell Kasir layar penuh tanpa bingkai dan sidebar",
                shell.WindowStyle == WindowStyle.None && shell.ResizeMode == ResizeMode.NoResize &&
                sidebarColumn.Width.Value == 0 && shell.WindowState == WindowState.Maximized,
                $"style={shell.WindowStyle} resize={shell.ResizeMode} sidebar={sidebarColumn.Width}");
            bootstrap.ToggleSidebarCommand.Execute(null);
            Check("Tombol Menu membuka sidebar sementara di Kasir",
                bootstrap.IsCashierActive && bootstrap.IsSidebarVisible && sidebarColumn.Width.Value > 0,
                $"sidebar={sidebarColumn.Width}");
            bootstrap.ToggleSidebarCommand.Execute(null);
            bootstrap.SelectedNav = bootstrap.NavItems.First(n => n.Title == "Beranda");
            Check("Keluar dari Kasir memulihkan bingkai dan sidebar",
                !bootstrap.IsCashierActive && bootstrap.IsSidebarVisible &&
                shell.WindowStyle == WindowStyle.SingleBorderWindow && shell.ResizeMode == ResizeMode.CanResize &&
                sidebarColumn.Width.Value > 0,
                $"style={shell.WindowStyle} resize={shell.ResizeMode} sidebar={sidebarColumn.Width}");
            shell.Close();

            OperatorSession.Save(new OperatorAccount(0, "nav.owner", "Nav Owner", "Pemilik", true), "ownerpass1");
            OperatorSession.Login("nav.owner", "ownerpass1");
            OperatorSession.Save(new OperatorAccount(0, "nav.kasir", "Nav Kasir", "Kasir", true), "kasirpass1");
            OperatorSession.Logout();
            Check("Kasir dapat login untuk uji navigasi", OperatorSession.Login("nav.kasir", "kasirpass1"));

            var cashier = new MainViewModel(startBackgroundServices: false);
            Check("Kasir hanya melihat halaman operasional",
                cashier.VisibleNavItems.Select(n => n.Title).SequenceEqual(new[] { "Kasir", "Label Harga", "Riwayat", "Kas" }),
                string.Join(",", cashier.VisibleNavItems.Select(n => n.Title)));
            Check("Sidebar kasir menyembunyikan grup tanpa akses",
                cashier.NavGroups.Single(g => g.Title == "Penjualan").VisibleItems.Select(n => n.Title).SequenceEqual(new[] { "Label Harga" }) &&
                cashier.NavGroups.Where(g => g.Title != "Penjualan").All(g => !g.IsVisible),
                string.Join(",", cashier.VisibleNavRoots.Select(r => r is NavGroup g ? g.Title : ((NavItem)r).Title)));
            var current = cashier.SelectedNav;
            cashier.SelectedNav = cashier.NavItems.First(n => n.Title == "Produk");
            Check("Halaman pemilik ditolak dengan pesan",
                ReferenceEquals(cashier.SelectedNav, current) && cashier.StatusMessage.Contains("pemilik"),
                cashier.StatusMessage);
            Check("Label operator mengikuti sesi",
                cashier.OperatorLabel.Contains("Nav Kasir") && cashier.OperatorLabel.Contains("Kasir"),
                cashier.OperatorLabel);
            Check("Aksi sidebar tersedia sebagai command",
                cashier.SwitchOperatorCommand is not null && cashier.ManageAccountsCommand is not null &&
                cashier.Settings.ManageAccountsCommand == cashier.ManageAccountsCommand);
            Check("Shell aplikasi tidak dibuka oleh host tes", !HeePOS.App.IsApplicationProcess);

            OperatorSession.Logout();
            OperatorSession.Login("nav.owner", "ownerpass1");
            OperatorSession.Save(new OperatorAccount(0, "nav.admin", "Nav Admin", "Admin", true), "adminpass1");
            OperatorSession.Logout();
            OperatorSession.Login("nav.admin", "adminpass1");
            var admin = new MainViewModel(startBackgroundServices: false);
            Check("Admin melihat semua halaman", admin.VisibleNavItems.Count == admin.NavItems.Count);
            admin.Settings.Refresh();
            var view = new HeePOS.Views.SettingsView { DataContext = admin.Settings };
            var window = new System.Windows.Window
            {
                Content = view, Width = 1000, Height = 700, Left = -3000,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual
            };
            window.Show();
            window.UpdateLayout();
            var tabs = (System.Windows.Controls.TabControl)((System.Windows.Controls.Grid)view.Content).Children
                .OfType<System.Windows.Controls.TabControl>().Single();
            var shown = tabs.Items.OfType<System.Windows.Controls.TabItem>()
                .Where(t => t.Visibility == System.Windows.Visibility.Visible).Select(t => t.Header?.ToString()).ToArray();
            Check("Admin hanya melihat tab Keamanan di Pengaturan",
                shown.SequenceEqual(new[] { "Keamanan" }) && ((System.Windows.Controls.TabItem)tabs.SelectedItem).Header?.ToString() == "Keamanan",
                string.Join(",", shown));
            if (Environment.GetEnvironmentVariable("HEEPOS_SHOT") is { Length: > 0 } shot)
                RenderInventoryVisual(view, 1000, 660, shot);
            window.Close();

            OperatorSession.Logout();
            OperatorSession.Login("nav.owner", "ownerpass1");
            var owner = new MainViewModel(startBackgroundServices: false);
            owner.Settings.Refresh();
            var about = new HeePOS.Views.SettingsView { DataContext = owner.Settings };
            var aboutWindow = new System.Windows.Window
            {
                Content = about, Width = 1000, Height = 700, Left = -3000,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual
            };
            aboutWindow.Show();
            var aboutTabs = ((System.Windows.Controls.Grid)about.Content).Children
                .OfType<System.Windows.Controls.TabControl>().Single();
            aboutTabs.SelectedItem = aboutTabs.Items.OfType<System.Windows.Controls.TabItem>()
                .Single(t => t.Header?.ToString() == "Tentang");
            aboutWindow.UpdateLayout();
            var changelog = HeePOS.Infrastructure.Markdown.ToDocument(owner.Settings.ChangelogText);
            Check("Riwayat perubahan tampil sebagai Markdown",
                changelog.Blocks.OfType<System.Windows.Documents.List>().Any());
            if (Environment.GetEnvironmentVariable("HEEPOS_SHOT") is { Length: > 0 } aboutShot)
                RenderInventoryVisual(about, 1000, 660, aboutShot);
            aboutWindow.Close();
        }
        finally
        {
            ClearOperators();
        }
    }

    private static void TestUpdateSettingsPersistence(SettingsRepository settings)
    {
        var originalSource = settings.UpdateSourceFolder;
        var originalAutoCheck = settings.UpdateAutoCheck;
        var originalUseGitHub = settings.UpdateUseGitHub;
        var originalRepository = settings.UpdateGitHubRepository;
        var pinWasEnabled = settings.PinEnabled;
        try
        {
            // Test sebelumnya meninggalkan PIN aktif; uji simpan tanpa jendela PIN.
            if (pinWasEnabled) settings.Set("pin.enabled", false);
            var auth = new AuthService(settings);
            var dialogs = new DialogService(auth, new ReceiptService(settings), settings);
            var viewModel = new SettingsViewModel(settings, auth, new BackupService(settings), dialogs);

            viewModel.UpdateAutoCheck = !originalAutoCheck;
            viewModel.UpdateUseGitHub = !originalUseGitHub;
            viewModel.UpdateGitHubRepository = "contoh/repo";
            var source = Path.Combine(Path.GetTempPath(), "heepos-update-setting-" + Guid.NewGuid().ToString("N"));
            viewModel.UpdateSource = source;
            Check("Perubahan pengaturan pembaruan belum tersimpan otomatis",
                settings.UpdateAutoCheck == originalAutoCheck &&
                settings.UpdateUseGitHub == originalUseGitHub &&
                settings.UpdateGitHubRepository == originalRepository &&
                settings.UpdateSourceFolder == originalSource);

            viewModel.UpdateUseGitHub = false;
            viewModel.SaveUpdateSettingsCommand.Execute(null);
            Check("Pengaturan pembaruan tersimpan lewat aksi Simpan",
                settings.UpdateAutoCheck == !originalAutoCheck &&
                settings.UpdateUseGitHub == false &&
                settings.UpdateGitHubRepository == "contoh/repo" &&
                settings.UpdateSourceFolder == source.Trim());
        }
        finally
        {
            settings.UpdateSourceFolder = originalSource;
            settings.UpdateAutoCheck = originalAutoCheck;
            settings.UpdateGitHubRepository = originalRepository;
            settings.UpdateUseGitHub = originalUseGitHub;
            if (pinWasEnabled) settings.Set("pin.enabled", true);
        }
    }

    private static void TestCashRequiresOpenShift()
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var cash = new CashDrawerRepository();
        var staleShift = cash.GetOpenShift();
        if (staleShift is not null) cash.Close(staleShift.Id, cash.GetExpectedCash(staleShift.Id), "Tutup sebelum uji");

        var product = new Product { Barcode = "SHIFT-POLICY", Name = "Uji kebijakan shift",
            Stock = 10, SellPrice = 5_000, CostPrice = 2_000 };
        products.Save(product);

        Sale Make(string method, long paid) => new()
        {
            Subtotal = 5_000, Total = 5_000, PaidAmount = paid, PaymentMethod = method,
            Items = { new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000 } }
        };

        var sold = sales.GetRecent(1000).Count;
        var cashSale = Make("Tunai", 10_000);
        var rejected = Rejects(() => sales.CreateSale(cashSale));
        Check("Penjualan tunai tanpa shift ditolak tanpa mutasi",
            rejected && products.GetById(product.Id)!.Stock == 10 && sales.GetRecent(1000).Count == sold,
            $"rejected={rejected} stok={products.GetById(product.Id)!.Stock}");

        var nonCash = sales.CreateSale(Make("QRIS", 5_000));
        Check("Penjualan nontunai tetap boleh tanpa shift",
            nonCash.Id > 0 && products.GetById(product.Id)!.Stock == 9 && nonCash.ShiftId is null,
            $"id={nonCash.Id} stok={products.GetById(product.Id)!.Stock} shift={nonCash.ShiftId}");

        var shift = cash.Open(100_000, "Uji", "Uji kebijakan tunai");
        var accepted = sales.CreateSale(Make("Tunai", 10_000));
        Check("Penjualan tunai memakai shift terbuka dan mencatat kas bersih",
            accepted.ShiftId == shift.Id && cash.GetExpectedCash(shift.Id) == 105_000,
            $"shift={accepted.ShiftId} expected={cash.GetExpectedCash(shift.Id)}");
        cash.Close(shift.Id, cash.GetExpectedCash(shift.Id), "Selesai uji kebijakan");
    }

    private static void TestHeldCarts()
    {
        var products = new ProductRepository();
        var carts = new HeldCartRepository();
        var sales = new SaleRepository();
        var product = new Product { Barcode = "HELD-CART", Name = "Keranjang tersimpan",
            Stock = 10, SellPrice = 5_000, CostPrice = 2_000 };
        products.Save(product);

        HeldCart Cart(string label, long qty, long discount = 0) => new()
        {
            Label = label,
            Items = { new HeldCartLine(product.Id, null, qty, discount) }
        };

        Check("Keranjang kosong atau label kosong ditolak",
            Rejects(() => carts.Save(new HeldCart())) &&
            Rejects(() => carts.Save(Cart("   ", 1))));
        Check("Jumlah/diskon keranjang invalid ditolak",
            Rejects(() => carts.Save(Cart("Meja", 0))) &&
            Rejects(() => carts.Save(Cart("Meja", 1, -1))) &&
            Rejects(() => carts.Save(new HeldCart { Label = "Meja", TransactionDiscount = -1 })));

        var cart = Cart("Meja 1", 2);
        carts.Save(cart);
        Check("Keranjang baru tersimpan dengan revisi awal",
            cart.Id > 0 && cart.Revision == 1, $"id={cart.Id} revisi={cart.Revision}");
        var loaded = carts.GetAll().Single(c => c.Id == cart.Id);
        Check("Keranjang dapat dimuat ulang dengan barang dan label",
            loaded.Label == "Meja 1" && loaded.Items.Count == 1 && loaded.Items[0].ProductId == product.Id &&
            loaded.Items[0].Qty == 2, $"{loaded.Label} {loaded.Items.Count}");

        var updated = Cart("Meja 1b", 3);
        updated.Id = cart.Id; updated.Revision = cart.Revision;
        carts.Save(updated);
        Check("Perubahan keranjang menaikkan revisi",
            updated.Revision == 2 && carts.GetAll().Single(c => c.Id == cart.Id).Label == "Meja 1b",
            updated.Revision.ToString());
        var stale = Cart("Meja basi", 1);
        stale.Id = cart.Id; stale.Revision = 1;
        Check("Revisi keranjang lama ditolak", Rejects(() => carts.Save(stale)));

        var stockBefore = products.GetById(product.Id)!.Stock;
        var staleSale = new Sale
        {
            Subtotal = 5_000, Total = 5_000, PaidAmount = 5_000, PaymentMethod = "QRIS",
            HeldCartId = cart.Id, HeldCartRevision = 999,
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000 } }
        };
        Check("Checkout dengan revisi keranjang lama ditolak tanpa mutasi",
            Rejects(() => sales.CreateSale(staleSale)) &&
            products.GetById(product.Id)!.Stock == stockBefore && carts.GetAll().Any(c => c.Id == cart.Id));

        var sale = new Sale
        {
            Subtotal = 5_000, Total = 5_000, PaidAmount = 5_000, PaymentMethod = "QRIS",
            HeldCartId = cart.Id, HeldCartRevision = updated.Revision,
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = 1, UnitPrice = 5_000, UnitCost = 2_000, LineTotal = 5_000 } }
        };
        sales.CreateSale(sale);
        Check("Checkout mengonsumsi keranjang dalam transaksi yang sama",
            sale.Id > 0 && !carts.GetAll().Any(c => c.Id == cart.Id));

        var deletable = Cart("Meja hapus", 1);
        carts.Save(deletable);
        Check("Hapus keranjang dengan revisi lama ditolak",
            Rejects(() => carts.Delete(deletable.Id, deletable.Revision + 1)) && carts.GetAll().Any(c => c.Id == deletable.Id));
        carts.Delete(deletable.Id, deletable.Revision);
        Check("Hapus keranjang dengan revisi benar berhasil", !carts.GetAll().Any(c => c.Id == deletable.Id));

        var limitedA = Cart("Batas A", 1); carts.Save(limitedA);
        var limitedB = Cart("Batas B", 1); carts.Save(limitedB);
        Check("Daftar keranjang dibatasi", carts.GetAll(1).Count == 1 && carts.GetAll().Count <= 100);
        carts.Delete(limitedA.Id, limitedA.Revision);
        carts.Delete(limitedB.Id, limitedB.Revision);
    }

    private static void TestAdditionalUnits()
    {
        var products = new ProductRepository();
        var units = new ProductUnitRepository();
        var sales = new SaleRepository();
        var product = new Product { Barcode = "UNIT-BASE", Name = "Produk satuan", Unit = "pcs",
            Stock = 24, SellPrice = 2_000, CostPrice = 1_000 };
        products.Save(product);

        var unit = new ProductUnit { ProductId = product.Id, Name = "dus", Barcode = "UNIT-DUS",
            Factor = 12, SellPrice = 22_000, IsActive = true };
        units.Save(unit);
        Check("Satuan tambahan tersimpan dan terbaca",
            unit.Id > 0 && units.GetAll(product.Id).Single().Factor == 12);

        Check("Nama satuan harus unik dan berbeda dari satuan dasar",
            RejectsAny(() => units.Save(new ProductUnit { ProductId = product.Id, Name = "DUS", Factor = 6, SellPrice = 12_000 })) &&
            Rejects(() => units.Save(new ProductUnit { ProductId = product.Id, Name = "pcs", Factor = 6, SellPrice = 12_000 })));
        Check("Konversi satuan invalid ditolak",
            Rejects(() => units.Save(new ProductUnit { ProductId = product.Id, Name = "kodi", Factor = 0, SellPrice = 1_000 })));
        Check("Barcode satuan tidak boleh bertabrakan dengan produk",
            RejectsAny(() => units.Save(new ProductUnit { ProductId = product.Id, Name = "krat", Barcode = "UNIT-BASE", Factor = 24, SellPrice = 40_000 })) &&
            RejectsAny(() => products.Save(new Product { Barcode = "UNIT-DUS", Name = "Bentrok", Stock = 0, SellPrice = 1_000 })));

        var sale = new Sale
        {
            Subtotal = 22_000, Total = 22_000, PaidAmount = 22_000, PaymentMethod = "QRIS",
            Items = { new SaleItem { ProductId = product.Id, Barcode = unit.Barcode, Name = product.Name,
                Qty = 1, UnitId = unit.Id, UnitName = "dus", UnitFactor = 12,
                UnitPrice = 22_000, UnitCost = 12_000, LineTotal = 22_000 } }
        };
        sales.CreateSale(sale);
        Check("Penjualan satuan tambahan memotong stok dasar",
            products.GetById(product.Id)!.Stock == 12, products.GetById(product.Id)!.Stock.ToString());
        var stored = sales.GetSale(sale.Id)!.Items[0];
        Check("Transaksi menyimpan snapshot satuan",
            stored.UnitId == unit.Id && stored.UnitName == "dus" && stored.UnitFactor == 12,
            $"{stored.UnitId}/{stored.UnitName}/{stored.UnitFactor}");

        sales.CreateReturn(sale.Id, new Dictionary<long, long> { [stored.Id] = 1 }, true, "Retur satuan");
        Check("Retur satuan mengembalikan stok dasar dan batch",
            products.GetById(product.Id)!.Stock == 24 &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 24,
            products.GetById(product.Id)!.Stock.ToString());

        var staleFactor = new Sale
        {
            Subtotal = 22_000, Total = 22_000, PaidAmount = 22_000, PaymentMethod = "QRIS",
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = 1, UnitId = unit.Id, UnitName = "dus", UnitFactor = 6,
                UnitPrice = 22_000, UnitCost = 6_000, LineTotal = 22_000 } }
        };
        Check("Snapshot satuan lama ditolak tanpa mutasi",
            Rejects(() => sales.CreateSale(staleFactor)) && products.GetById(product.Id)!.Stock == 24);

        unit.IsActive = false; units.Save(unit);
        var inactive = new Sale
        {
            Subtotal = 22_000, Total = 22_000, PaidAmount = 22_000, PaymentMethod = "QRIS",
            Items = { new SaleItem { ProductId = product.Id, Name = product.Name,
                Qty = 1, UnitId = unit.Id, UnitName = "dus", UnitFactor = 12,
                UnitPrice = 22_000, UnitCost = 12_000, LineTotal = 22_000 } }
        };
        Check("Satuan nonaktif tidak dapat dijual", Rejects(() => sales.CreateSale(inactive)));
    }

    private static void TestPriceRules()
    {
        var products = new ProductRepository();
        var sales = new SaleRepository();
        var product = new Product { Barcode = "PRICE-RULE", Name = "Produk promo",
            Stock = 20, SellPrice = 2_000, CostPrice = 1_000 };
        products.Save(product);
        var today = DateTime.Today;

        RetailPricing.Save(new PriceRule(0, product.Id, null, "Promo 3", 3, 1_500, false, today, today, true));
        RetailPricing.Save(new PriceRule(0, product.Id, null, "Khusus member", 5, 1_400, true, today, today, true));
        Check("Aturan harga berlaku mulai jumlah minimum",
            RetailPricing.Price(product.Id, null, 2, false, 2_000) == 2_000 &&
            RetailPricing.Price(product.Id, null, 3, false, 2_000) == 1_500);
        Check("Aturan member hanya berlaku untuk member dan memilih termurah",
            RetailPricing.Price(product.Id, null, 5, false, 2_000) == 1_500 &&
            RetailPricing.Price(product.Id, null, 5, true, 2_000) == 1_400);

        var expired = new PriceRule(0, product.Id, null, "Kedaluwarsa", 1, 1_000, false,
            today.AddDays(-5), today.AddDays(-1), true);
        RetailPricing.Save(expired);
        Check("Aturan di luar periode tidak dipakai",
            RetailPricing.Price(product.Id, null, 1, false, 2_000) == 2_000);
        Check("Aturan invalid ditolak",
            Rejects(() => RetailPricing.Save(new PriceRule(0, product.Id, null, "", 1, 1_000, false, today, today, true))) &&
            Rejects(() => RetailPricing.Save(new PriceRule(0, product.Id, null, "Nol", 0, 1_000, false, today, today, true))) &&
            Rejects(() => RetailPricing.Save(new PriceRule(0, product.Id, null, "Harga nol", 1, 0, false, today, today, true))) &&
            Rejects(() => RetailPricing.Save(new PriceRule(0, product.Id, null, "Periode", 1, 1_000, false, today, today.AddDays(-1), true))));

        Sale Make(long qty, long price) => new()
        {
            Subtotal = qty * price, Total = qty * price, PaidAmount = qty * price, PaymentMethod = "QRIS",
            Items = { new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = qty, UnitPrice = price, UnitCost = 1_000, LineTotal = qty * price } }
        };
        var stock = products.GetById(product.Id)!.Stock;
        Check("Checkout memakai harga promo yang berlaku",
            Rejects(() => sales.CreateSale(Make(3, 2_000))) && products.GetById(product.Id)!.Stock == stock);
        var promo = sales.CreateSale(Make(3, 1_500));
        Check("Harga promo tersimpan setelah validasi ulang",
            promo.Total == 4_500 && products.GetById(product.Id)!.Stock == stock - 3,
            $"total={promo.Total} stok={products.GetById(product.Id)!.Stock}");

        var unit = new ProductUnit { ProductId = product.Id, Name = "pak", Factor = 5, SellPrice = 9_000, IsActive = true };
        new ProductUnitRepository().Save(unit);
        RetailPricing.Save(new PriceRule(0, product.Id, unit.Id, "Promo pak", 1, 8_000, false, today, today, true));
        Check("Aturan harga per satuan hanya berlaku pada satuan itu",
            RetailPricing.Price(product.Id, unit.Id, 1, false, 9_000) == 8_000 &&
            RetailPricing.Price(product.Id, null, 1, false, 2_000) == 2_000);
    }

    private static void TestSupplierFinance()
    {
        var suppliers = new SupplierRepository();
        var finance = new SupplierFinanceRepository();
        var orders = new PurchaseOrderRepository();
        var products = new ProductRepository();
        var cash = new CashDrawerRepository();
        var supplier = new Supplier { Name = "Pemasok Keuangan Uji" };
        suppliers.Save(supplier);

        finance.AddOpeningInvoice(supplier.Id, "FAK-OPEN-UJI", DateTime.Today, DateTime.Today.AddDays(30),
            100_000, "Saldo awal uji");
        var opening = finance.GetInvoices("FAK-OPEN-UJI").Single();
        Check("Faktur saldo awal tersimpan dengan sisa utang",
            opening.Total == 100_000 && opening.Balance == 100_000, opening.Balance.ToString());
        Check("Pembayaran melebihi sisa utang dan transfer tanpa referensi ditolak",
            Rejects(() => finance.Pay(opening.Id, 150_000, "Transfer", "X")) &&
            Rejects(() => finance.Pay(opening.Id, 1_000, "Transfer", "")) &&
            finance.GetInvoice(opening.Id).Paid == 0);

        var shift = cash.Open(100_000, "Uji", "Keuangan pemasok");
        finance.Pay(opening.Id, 40_000, "Tunai", "");
        Check("Pembayaran tunai pemasok mengurangi kas dan utang",
            finance.GetInvoice(opening.Id).Balance == 60_000 && cash.GetExpectedCash(shift.Id) == 60_000,
            $"saldo={finance.GetInvoice(opening.Id).Balance} kas={cash.GetExpectedCash(shift.Id)}");
        finance.Pay(opening.Id, 60_000, "Transfer", "TRF-LUNAS");
        Check("Pelunasan transfer menutup utang",
            finance.GetInvoice(opening.Id).Balance == 0 && finance.GetInvoice(opening.Id).StatusLabel == "Lunas");
        Check("Ringkasan utang hanya memuat tagihan terbuka",
            finance.GetDebtSummary().Contains("Total utang") && !finance.GetDebtSummary().Contains("FAK-OPEN-UJI"));

        var product = new Product { Barcode = "SUP-RET-PROD", Name = "Barang retur pemasok",
            Stock = 0, SellPrice = 5_000, CostPrice = 1_000 };
        products.Save(product);
        var po = new PurchaseOrder
        {
            SupplierId = supplier.Id,
            Items = { new PurchaseOrderItem { ProductId = product.Id, Barcode = product.Barcode,
                Name = product.Name, Qty = 5, UnitCost = 1_000, UnitName = "pcs", UnitFactor = 1 } }
        };
        orders.Save(po);
        orders.Receive(po.Id, null, "FAK-PO-UJI", DateTime.Today.AddDays(14));
        var invoice = finance.GetInvoices("FAK-PO-UJI").Single();
        Check("Penerimaan PO membuat tagihan dan menambah stok",
            invoice.Total == 5_000 && products.GetById(product.Id)!.Stock == 5,
            $"tagihan={invoice.Total} stok={products.GetById(product.Id)!.Stock}");

        finance.Pay(invoice.Id, 5_000, "Transfer", "TRF-PO");
        var lines = finance.GetReturnLines(invoice.Id);
        Check("Baris retur pemasok memuat sisa penerimaan dan batch",
            lines.Count == 1 && lines[0].ReturnableQty == 5 && lines[0].BatchStock == 5,
            string.Join(",", lines.Select(l => l.ReturnableQty)));

        var other = finance.GetReturnLines(opening.Id);
        Check("Baris retur dari faktur lain ditolak",
            other.Count == 0 && Rejects(() => finance.Return(opening.Id,
                new[] { new SupplierReturnRequest(lines[0].ReceiptItemId, 1) }, "Belum diterima", "Salah faktur")));

        finance.Return(invoice.Id, new[] { new SupplierReturnRequest(lines[0].ReceiptItemId, 2) },
            "Belum diterima", "Barang rusak", expectedBalance: 0);
        var afterReturn = finance.GetInvoice(invoice.Id);
        Check("Retur pemasok mengurangi stok, batch, dan mencatat refund tertunda",
            afterReturn.Returned == 2_000 && afterReturn.PendingRefund == 2_000 &&
            products.GetById(product.Id)!.Stock == 3 &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 3,
            $"retur={afterReturn.Returned} pending={afterReturn.PendingRefund} stok={products.GetById(product.Id)!.Stock}");
        Check("Retur melebihi sisa penerimaan ditolak",
            Rejects(() => finance.Return(invoice.Id, new[] { new SupplierReturnRequest(lines[0].ReceiptItemId, 99) },
                "Belum diterima", "Berlebih")));
        Check("Laporan tagihan memuat refund yang menunggu",
            finance.GetStatement(invoice.Id).Contains("Menunggu refund") &&
            finance.GetStatement(invoice.Id).Contains("Rp 2.000"));

        Check("Refund melebihi saldo tertunda ditolak dan transfer wajib referensi",
            Rejects(() => finance.ReceiveRefund(invoice.Id, 2_500, "Transfer", "R")) &&
            Rejects(() => finance.ReceiveRefund(invoice.Id, 1_000, "Transfer", "")));
        finance.ReceiveRefund(invoice.Id, 1_000, "Transfer", "R1");
        Check("Refund transfer mengurangi saldo tertunda",
            finance.GetInvoice(invoice.Id).PendingRefund == 1_000,
            finance.GetInvoice(invoice.Id).PendingRefund.ToString());
        var cashBefore = cash.GetExpectedCash(shift.Id);
        finance.ReceiveRefund(invoice.Id, 1_000, "Tunai", "");
        Check("Refund tunai masuk ke kas dan menutup saldo tertunda",
            finance.GetInvoice(invoice.Id).PendingRefund == 0 && cash.GetExpectedCash(shift.Id) == cashBefore + 1_000,
            $"pending={finance.GetInvoice(invoice.Id).PendingRefund} kas={cash.GetExpectedCash(shift.Id)}");

        cash.Close(shift.Id, cash.GetExpectedCash(shift.Id), "Selesai keuangan");
    }

    private static void TestExpensesAndLosses()
    {
        var cash = new CashDrawerRepository();
        var expenses = new ExpenseRepository();
        var business = new BusinessReportRepository();
        var products = new ProductRepository();
        var losses = new StockLossRepository();
        var shift = cash.Open(200_000, "Uji", "Biaya dan kerugian");

        business.AddExpense("Listrik", 50_000, "Tunai", "", "Token listrik");
        Check("Biaya tunai mengurangi kas shift",
            cash.GetExpectedCash(shift.Id) == 150_000, cash.GetExpectedCash(shift.Id).ToString());
        var recorded = expenses.GetAll(DateTime.Today, DateTime.Today, false);
        var expense = recorded.Single(e => e.Category == "Listrik" && e.Amount == 50_000);
        Check("Riwayat biaya menampilkan data aktif", !expense.IsCancelled && expense.Method == "Tunai");

        expenses.Cancel(expense.Id, "Salah input", "");
        Check("Pembatalan biaya mengembalikan kas dan hanya sekali",
            cash.GetExpectedCash(shift.Id) == 200_000 &&
            expenses.GetAll(DateTime.Today, DateTime.Today, false).All(e => e.Category != "Listrik") &&
            Rejects(() => expenses.Cancel(expense.Id, "Ulangi", "")));
        Check("Biaya batal tetap terlihat pada riwayat lengkap",
            expenses.GetAll(DateTime.Today, DateTime.Today, true).Single(e => e.Id == expense.Id).IsCancelled);

        business.AddExpense("Sewa", 200_000, "Transfer", "TRF-SEWA", "Sewa kios");
        var transfer = expenses.GetAll(DateTime.Today, DateTime.Today, false).Single(e => e.Category == "Sewa");
        Check("Pembatalan transfer wajib referensi",
            Rejects(() => expenses.Cancel(transfer.Id, "Batal", "")) &&
            !expenses.GetAll(DateTime.Today, DateTime.Today, true).Single(e => e.Id == transfer.Id).IsCancelled);
        expenses.Cancel(transfer.Id, "Batal transfer", "TRF-BALIK");
        Check("Pembatalan transfer tersimpan dengan referensi",
            expenses.GetAll(DateTime.Today, DateTime.Today, true).Single(e => e.Id == transfer.Id).CancellationReference == "TRF-BALIK");
        Check("Laporan biaya memakai nilai bersih dan pembatalan",
            business.Load(DateTime.Today, DateTime.Today, false).Contains("Biaya operasional bersih"));

        var expired = new Product { Barcode = "LOSS-EXPIRED", Name = "Barang kedaluwarsa",
            Unit = "pcs", Stock = 0, SellPrice = 5_000, CostPrice = 3_000 };
        products.Save(expired);
        products.StockIn(expired.Id, 10, 3_000, "", DateTime.Today.AddDays(-1), "Batch kedaluwarsa");
        var snapshot = products.GetById(expired.Id)!;
        var batch = products.GetBatches(expired.Id).Single();

        losses.Record(snapshot, batch, 2, "Kedaluwarsa", "Dimusnahkan");
        Check("Kerugian stok mengurangi stok dan batch",
            products.GetById(expired.Id)!.Stock == 8 &&
            products.GetBatches(expired.Id, false).Single().QtyRemaining == 8,
            $"stok={products.GetById(expired.Id)!.Stock}");
        var history = losses.GetAll(DateTime.Today, DateTime.Today);
        Check("Riwayat kerugian menyimpan snapshot harga beli",
            history.Any(l => l.ProductId == expired.Id && l.Qty == 2 && l.UnitCost == 3_000 && l.TotalCost == 6_000),
            string.Join(",", history.Select(l => l.TotalCost)));
        Check("Laporan kerugian memuat total dan jenis",
            losses.LoadReport(DateTime.Today, DateTime.Today).Contains("TOTAL KERUGIAN") &&
            losses.LoadReport(DateTime.Today, DateTime.Today).Contains("Rp 6.000"));

        Check("Snapshot stok lama dan jumlah berlebih ditolak",
            Rejects(() => losses.Record(snapshot, batch, 1, "Rusak", "Basi")) &&
            Rejects(() => losses.Record(products.GetById(expired.Id)!, products.GetBatches(expired.Id, false).Single(),
                99, "Rusak", "Berlebih")) &&
            products.GetById(expired.Id)!.Stock == 8);
        Check("Jenis atau alasan kerugian invalid ditolak",
            Rejects(() => losses.Record(products.GetById(expired.Id)!, products.GetBatches(expired.Id, false).Single(),
                1, "Hilang di rak", "Salah jenis")));

        var fresh = new Product { Barcode = "LOSS-FRESH", Name = "Barang masih segar",
            SellPrice = 5_000, CostPrice = 2_000, Stock = 0 };
        products.Save(fresh);
        products.StockIn(fresh.Id, 5, 2_000, "", DateTime.Today.AddDays(30), "Masih segar");
        Check("Kedaluwarsa ditolak untuk batch yang belum jatuh tempo",
            Rejects(() => losses.Record(products.GetById(fresh.Id)!, products.GetBatches(fresh.Id).Single(),
                1, "Kedaluwarsa", "Belum waktunya")));

        using (var c = Db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER reject_loss BEFORE INSERT ON stock_losses BEGIN SELECT RAISE(ABORT,'loss failure'); END";
            cmd.ExecuteNonQuery();
        }
        var failed = false;
        try
        {
            losses.Record(products.GetById(expired.Id)!, products.GetBatches(expired.Id, false).Single(),
                1, "Rusak", "Gagal audit");
        }
        catch (SqliteException) { failed = true; }
        using (var c = Db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DROP TRIGGER reject_loss";
            cmd.ExecuteNonQuery();
        }
        Check("Kegagalan pencatatan kerugian rollback stok dan batch",
            failed && products.GetById(expired.Id)!.Stock == 8 &&
            products.GetBatches(expired.Id, false).Single().QtyRemaining == 8);

        cash.Close(shift.Id, cash.GetExpectedCash(shift.Id), "Selesai biaya");
        Check("Biaya tunai tanpa shift ditolak",
            Rejects(() => business.AddExpense("Air", 10_000, "Tunai", "", "Tanpa shift")));
    }

    private static void TestReorderSuggestions()
    {
        var products = new ProductRepository();
        var suppliers = new SupplierRepository();
        var orders = new PurchaseOrderRepository();
        var reorder = new ReorderRepository();
        var product = new Product { Barcode = "REORDER-UNIQUE", Name = "Saran belanja unik",
            Unit = "pcs", Stock = 2, MinStock = 5, CostPrice = 1_000, SellPrice = 2_000 };
        products.Save(product);
        var supplier = new Supplier { Name = "Pemasok Saran Uji" };
        suppliers.Save(supplier);

        var suggestion = reorder.GetAll("REORDER-UNIQUE", 2).Single();
        Check("Saran belanja menghitung target dan kekurangan",
            suggestion.Target == 10 && suggestion.Incoming == 0 && suggestion.SuggestedQty == 8,
            $"target={suggestion.Target} masuk={suggestion.Incoming} saran={suggestion.SuggestedQty}");

        var draftPo = new PurchaseOrder
        {
            SupplierId = supplier.Id,
            Items = { new PurchaseOrderItem { ProductId = product.Id, Barcode = product.Barcode,
                Name = product.Name, Qty = 3, UnitCost = 1_000, UnitName = "pcs", UnitFactor = 1 } }
        };
        orders.Save(draftPo);
        suggestion = reorder.GetAll("REORDER-UNIQUE", 2).Single();
        Check("Sisa PO draf mengurangi saran belanja",
            suggestion.Incoming == 3 && suggestion.SuggestedQty == 5,
            $"masuk={suggestion.Incoming} saran={suggestion.SuggestedQty}");

        var created = reorder.CreateDraft(supplier.Id, new[] { new ReorderRequest(suggestion, 5) }, 2, "Uji saran");
        Check("Saran belanja dapat dibuat menjadi draf PO",
            created.Id > 0 && created.Items.Count == 1 && created.Items[0].Qty == 5,
            $"id={created.Id} items={created.Items.Count}");
        Check("Draf baru langsung dihitung sebagai barang masuk",
            reorder.GetAll("REORDER-UNIQUE", 2).Single().SuggestedQty == 0);

        var count = orders.GetAll(DateTime.Today, DateTime.Today).Count;
        products.AdjustStock(product.Id, 10, "Stok bertambah");
        Check("Snapshot saran lama ditolak saat stok berubah",
            Rejects(() => reorder.CreateDraft(supplier.Id, new[] { new ReorderRequest(suggestion, 5) }, 2, "Basi")) &&
            orders.GetAll(DateTime.Today, DateTime.Today).Count == count);

        Check("Parameter saran belanja invalid ditolak",
            Rejects(() => reorder.GetAll("", 0)) && Rejects(() => reorder.GetAll("", 11)) &&
            Rejects(() => reorder.GetAll("", 2, -1)) &&
            Rejects(() => reorder.CreateDraft(supplier.Id, Array.Empty<ReorderRequest>(), 2, "")));
    }

    private static void TestOperatorAccounts(SettingsRepository settings)
    {
        void ClearOperators()
        {
            OperatorSession.Logout();
            using var c = Db.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM operators";
            cmd.ExecuteNonQuery();
        }

        ClearOperators();
        try
        {
            var owner = new OperatorAccount(0, "pemilik.uji", "Pemilik Uji", "Pemilik", true);
            OperatorSession.Save(owner, "pemilik123");
            Check("Akun pertama harus pemilik", OperatorSession.Configured && !OperatorSession.IsOwner);

            var cashier = new OperatorAccount(0, "kasir.uji", "Kasir Uji", "Kasir", true);
            Check("Akun tambahan memerlukan pemilik masuk",
                Rejects(() => OperatorSession.Save(new OperatorAccount(0, "kasir.awal", "Kasir Awal", "Kasir", true), "kasira123")));

            Check("Login pemilik membuka hak akses", OperatorSession.Login("pemilik.uji", "pemilik123") && OperatorSession.IsOwner);
            OperatorSession.Save(cashier, "kasir1234");
            Check("Kasir tersimpan dengan kata sandi minimum",
                OperatorSession.Accounts().Any(a => a.Username == "kasir.uji" && a.Role == "Kasir") &&
                Rejects(() => OperatorSession.Save(new OperatorAccount(0, "kasir.pendek", "Kasir Pendek", "Kasir", true), "pendek")));

            var onlyOwner = OperatorSession.Accounts().Single(a => a.Role == "Pemilik");
            onlyOwner = onlyOwner with { Active = false };
            Check("Pemilik aktif terakhir tidak dapat dinonaktifkan",
                Rejects(() => OperatorSession.Save(onlyOwner, "")));

            Check("Kasir masuk tanpa hak pemilik",
                OperatorSession.Login("kasir.uji", "kasir1234") && !OperatorSession.IsOwner &&
                Rejects(() => OperatorSession.RequireOwner()));
            Check("Persetujuan hanya diterima dari akun pemilik",
                !OperatorSession.Approve("kasir.uji", "kasir1234") &&
                OperatorSession.Approve("pemilik.uji", "pemilik123"));

            using (OperatorSession.BeginApproval("unit-test", "pemilik.uji"))
            using (var c = Db.Open())
            using (var tx = c.BeginTransaction())
            {
                Check("Cakupan persetujuan hanya berlaku untuk tindakan yang diminta",
                    OperatorSession.HasApproval(c, tx, "unit-test") && !OperatorSession.HasApproval(c, tx, "lain"));
                tx.Rollback();
            }

            OperatorSession.Logout();
            for (var i = 0; i < 5; i++)
            {
                try { OperatorSession.Login("kasir.uji", "salah1234"); }
                catch (InvalidOperationException) { }
            }
            var locked = false;
            try { OperatorSession.Login("kasir.uji", "kasir1234"); } catch (InvalidOperationException) { locked = true; }
            Check("Lima login gagal mengunci akun sementara", locked);
            using (var c = Db.Open())
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "UPDATE operators SET failures=0, locked_until='' WHERE username='kasir.uji'";
                cmd.ExecuteNonQuery();
            }
            Check("Akun dapat dipakai kembali setelah kunci berakhir",
                OperatorSession.Login("kasir.uji", "kasir1234"));
            OperatorSession.Logout();

            var audits = settings.GetAuditLogs();
            Check("Audit operator mencatat login, kegagalan, dan persetujuan",
                audits.Any(a => a.Action == "operator.login") &&
                audits.Any(a => a.Action == "operator.failed") &&
                audits.Any(a => a.Action == "operator.approval"));
        }
        finally
        {
            ClearOperators();
        }
    }
}
