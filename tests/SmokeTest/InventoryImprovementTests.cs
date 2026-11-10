using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using HeePOS.Views;
using Microsoft.Data.Sqlite;

namespace SmokeTest;

internal static partial class Program
{
    internal const string DropSchema7 = "DROP TABLE member_point_history; ";
    internal const string DropSchema6 = DropSchema7 + "DROP TRIGGER product_price_insert; DROP TRIGGER product_price_update; DROP TABLE product_price_history; ALTER TABLE stock_opnames DROP COLUMN revision; ";

    private static void TestInventoryImprovements(SettingsRepository settings, string temp)
    {
        void Sql(string sql)
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is InvalidOperationException or SqliteException) { return true; }
        }
        var products = new ProductRepository();
        var history = new PriceHistoryRepository();
        var product = new Product { Barcode = "INV-NEW", Name = "Barang Uji Harga dan Opname", Stock = 10, CostPrice = 1000, SellPrice = 2000 };
        products.Save(product);
        var first = history.GetPage(product.Id).Single();
        Check("Harga awal produk dicatat tanpa harga lama palsu", first.Kind == "Created" && first.OldCost is null && first.NewCost == 1000 && first.NewSell == 2000);
        product.Name += " Baru"; products.Save(product);
        Check("Ubah nama tidak menggandakan riwayat harga", history.GetPage(product.Id).Count == 1);
        product.CostPrice = 1200; product.SellPrice = 2500; products.Save(product);
        var latest = history.GetPage(product.Id)[0];
        Check("Perubahan beli dan jual mencatat harga sebelum dan sesudah", latest.OldCost == 1000 && latest.NewCost == 1200 && latest.OldSell == 2000 && latest.NewSell == 2500);
        product.SellPrice = 2600; products.SaveBatch([product]);
        Check("Jalur impor batch mencatat perubahan harga", history.GetPage(product.Id)[0].NewSell == 2600);
        products.StockIn(product.Id, 10, 1800, "Uji", null, "Uji harga rata-rata");
        Check("Stok masuk mencatat perubahan biaya rata-rata", history.GetPage(product.Id)[0].NewCost == 1500);
        var suppliers = new SupplierRepository(); var supplier = new Supplier { Name = "Pemasok Uji Cetak" }; suppliers.Save(supplier);
        var orders = new PurchaseOrderRepository();
        var order = new PurchaseOrder { SupplierId = supplier.Id, SupplierName = supplier.Name, OrderDate = DateTime.Today,
            Note = "Kirim bertahap", Items = { new PurchaseOrderItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name, Qty = 20, UnitCost = 2100 } } };
        orders.Save(order); orders.Receive(order.Id, [new(orders.GetById(order.Id)!.Items[0].Id, 10)]);
        Check("Penerimaan PO mencatat biaya rata-rata", history.GetPage(product.Id)[0].NewCost == 1700);
        var count = history.GetPage(product.Id).Count;
        Sql("CREATE TRIGGER reject_history BEFORE INSERT ON product_price_history BEGIN SELECT RAISE(ABORT,'history failure'); END");
        var changed = products.GetById(product.Id)!; changed.SellPrice = 9999;
        var rejected = Rejected(() => products.Save(changed));
        Sql("DROP TRIGGER reject_history");
        Check("Riwayat gagal membatalkan perubahan harga", rejected && products.GetById(product.Id)!.SellPrice == 2600 && history.GetPage(product.Id).Count == count);
        Sql("CREATE TRIGGER reject_price_audit BEFORE INSERT ON audit_logs WHEN NEW.action='product.update' BEGIN SELECT RAISE(ABORT,'audit failure'); END");
        rejected = Rejected(() => products.Save(changed)); Sql("DROP TRIGGER reject_price_audit");
        Check("Audit gagal rollback harga dan riwayat bersama", rejected && products.GetById(product.Id)!.SellPrice == 2600 && history.GetPage(product.Id).Count == count);
        var second = new Product { Barcode = "INV-SECOND", Name = "Barang Lain", Stock = 7, CostPrice = 300, SellPrice = 800 }; products.Save(second);
        var page1 = history.GetPage(product.Id, 0, 2); var page2 = history.GetPage(product.Id, 2, 2);
        Check("Riwayat harga difilter per produk dan halaman tidak tumpang tindih", page1.All(i => i.NewSell != 800) && !page1.Select(i => i.Id).Intersect(page2.Select(i => i.Id)).Any() && page1[0].Id > page2[0].Id);

        var opnames = new StockOpnameRepository();
        StockOpname Draft(Product p, long physical) => new() { Note = "Hitung bertahap", Items = { new StockOpnameItem { ProductId = p.Id, SystemStock = p.Stock, PhysicalStock = physical } } };
        product = products.GetById(product.Id)!;
        var draft = Draft(product, 28); opnames.SaveDraft(draft);
        Check("Simpan draf tidak mengubah stok atau batch", draft.Id > 0 && products.GetById(product.Id)!.Stock == 30 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 30);
        var resumed = new StockOpnameRepository().GetById(draft.Id)!;
        Check("Draf dapat dilanjutkan dari repository baru", resumed.Status == "Draft" && resumed.Note == draft.Note && resumed.Items.Single().PhysicalStock == 28 && resumed.Items[0].SystemStock == 30);
        var stale = opnames.GetById(draft.Id)!;
        resumed.Items[0].PhysicalStock = 27; opnames.SaveDraft(resumed);
        Check("Penyimpanan draf lama ditolak", Rejected(() => opnames.SaveDraft(stale)) && opnames.GetById(draft.Id)!.Items[0].PhysicalStock == 27);
        Check("Penyelesaian dengan revisi lama ditolak", Rejected(() => opnames.CompleteDraft(stale.Id, stale.Revision)) && products.GetById(product.Id)!.Stock == 30);
        products.AdjustStock(product.Id, -1, "Penjualan/koreksi selama draf");
        Check("Stok berubah selama draf memblokir penyelesaian", Rejected(() => opnames.CompleteDraft(resumed.Id, resumed.Revision)) && opnames.GetById(resumed.Id)!.Status == "Draft" && products.GetById(product.Id)!.Stock == 29);
        resumed.Items[0].SystemStock = 29; resumed.Items[0].PhysicalStock = 27; opnames.SaveDraft(resumed);
        Sql("CREATE TRIGGER reject_opname_audit BEFORE INSERT ON audit_logs WHEN NEW.action='opname.commit' BEGIN SELECT RAISE(ABORT,'opname audit failure'); END");
        rejected = Rejected(() => opnames.CompleteDraft(resumed.Id, resumed.Revision)); Sql("DROP TRIGGER reject_opname_audit");
        Check("Gagal audit penyelesaian rollback stok batch dan status", rejected && products.GetById(product.Id)!.Stock == 29 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 29 && opnames.GetById(resumed.Id)!.Status == "Draft");
        opnames.CompleteDraft(resumed.Id, resumed.Revision);
        Check("Selesaikan draf menyesuaikan stok dan batch", products.GetById(product.Id)!.Stock == 27 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 27 && opnames.GetById(resumed.Id) is { Status: "Completed", CompletedAt: not null });
        Check("Draf selesai tidak dapat diterapkan dua kali atau diedit", Rejected(() => opnames.CompleteDraft(resumed.Id, resumed.Revision)) && Rejected(() => opnames.SaveDraft(resumed)) && products.GetById(product.Id)!.Stock == 27);
        var unchanged = Draft(second, 7); opnames.SaveDraft(unchanged); opnames.CompleteDraft(unchanged.Id, unchanged.Revision);
        Check("Barang tanpa selisih tetap dicatat sebagai hasil hitung", opnames.GetById(unchanged.Id)!.Items.Single().Difference == 0 && products.GetById(second.Id)!.Stock == 7);
        var zero = Draft(second, 0); opnames.SaveDraft(zero); opnames.CompleteDraft(zero.Id, zero.Revision);
        Check("Hitung fisik nol berbeda dari belum dihitung", products.GetById(second.Id)!.Stock == 0 && opnames.GetById(zero.Id)!.Items[0].PhysicalStock == 0);
        var invalid = Draft(second, -1);
        Check("Draf negatif ditolak tanpa ID palsu", Rejected(() => opnames.SaveDraft(invalid)) && invalid.Id == 0);
        invalid = Draft(second, 1); invalid.Items.Add(new() { ProductId = long.MaxValue, SystemStock = 0, PhysicalStock = 1 });
        var beforeDrafts = opnames.GetAll().Count;
        Check("Baris invalid membatalkan seluruh penyimpanan draf", Rejected(() => opnames.SaveDraft(invalid)) && invalid.Id == 0 && opnames.GetAll().Count == beforeDrafts);
        var conflict = Draft(products.GetById(product.Id)!, 26);
        conflict.Items.Add(new() { ProductId = second.Id, SystemStock = 999, PhysicalStock = 1 }); opnames.SaveDraft(conflict);
        Check("Konflik baris berikutnya rollback penyesuaian baris pertama", Rejected(() => opnames.CompleteDraft(conflict.Id, conflict.Revision)) && products.GetById(product.Id)!.Stock == 27 && products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 27);
        Check("Filter sesi memisahkan draf dan selesai", opnames.GetAll(status: "Draft").All(i => i.Status == "Draft") && opnames.GetAll(status: "Completed").All(i => i.Status == "Completed"));

        order = orders.GetById(order.Id)!;
        var body = InventoryDocuments.PurchaseOrder(order);
        Check("Dokumen PO mencantumkan status qty diterima sisa dan total", body.Contains(order.Number) && body.Contains("Diterima sebagian") && body.Contains("Diterima 10") && body.Contains("Sisa 10") && body.Contains("42.000") && body.Contains("Kirim bertahap"));
        var receipt = new ReceiptService(settings);
        var doc = receipt.BuildReportDocument("PURCHASE ORDER", body, new(793.7, 1122.5, 48, 11, "Segoe UI", true, 210));
        Check("Dokumen cetak PO berisi data pemasok dan barang", new TextRange(doc.ContentStart, doc.ContentEnd).Text.Contains(supplier.Name));
        var longOrder = new PurchaseOrder { Number = "PO-LONG", SupplierName = supplier.Name, OrderDate = DateTime.Today };
        longOrder.Items = Enumerable.Range(1, 150).Select(i => new PurchaseOrderItem
            { Barcode = $"LONG-{i}", Name = $"Barang panjang nomor {i} dengan ukuran dan kemasan yang perlu terbaca lengkap pada dokumen pemesanan", Qty = 1, UnitCost = 500, LineTotal = 500 }).ToList();
        var longDoc = receipt.BuildReportDocument("PURCHASE ORDER", InventoryDocuments.PurchaseOrder(longOrder), new(793.7, 1122.5, 48, 11, "Segoe UI", true, 210));
        var longPaginator = ((IDocumentPaginatorSource)longDoc).DocumentPaginator; longPaginator.ComputePageCount();
        Check("PO panjang mengalir ke beberapa halaman A4", longPaginator.PageCount > 1 && new TextRange(longDoc.ContentStart, longDoc.ContentEnd).Text.Contains("LONG-150"));
        var draftBody = InventoryDocuments.StockOpname(opnames.GetById(conflict.Id)!);
        Check("Cetak draf opname diberi penanda stok belum disesuaikan", draftBody.Contains("DRAF") && draftBody.Contains("stok belum disesuaikan"));
        var row = new OpnameRow(second);
        Check("Baris opname baru belum dihitung", row.PhysicalStock is null && row.Difference is null);
        row.PhysicalStock = 0;
        Check("Input nol pada opname dihitung", row.PhysicalStock.HasValue);
        var negative = false; try { row.PhysicalStock = -1; } catch (ArgumentException) { negative = true; }
        Check("Input negatif UI opname ditolak", negative && row.PhysicalStock == 0);

        var baseline = Path.Combine(temp, "inventory-schema6.db");
        using (var conn = Db.Open()) using (var dest = new SqliteConnection($"Data Source={baseline};Pooling=False")) { dest.Open(); conn.BackupDatabase(dest); }
        Check("Backup skema baru dengan trigger resmi dapat divalidasi", new RestoreService().Validate(baseline).IsValid);
        var altered = Path.Combine(temp, "inventory-tampered-trigger.db"); File.Copy(baseline, altered);
        using (var conn = new SqliteConnection($"Data Source={altered};Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TRIGGER product_price_update; CREATE TRIGGER product_price_update AFTER UPDATE ON products BEGIN DELETE FROM audit_logs; END;"; cmd.ExecuteNonQuery();
        }
        Check("Backup dengan nama trigger resmi tetapi isi diubah ditolak", !new RestoreService().Validate(altered).IsValid);
        var legacy = Path.Combine(temp, "inventory-schema5.db"); File.Copy(baseline, legacy);
        using (var conn = new SqliteConnection($"Data Source={legacy};Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand(); cmd.CommandText = DropSchema6 + "PRAGMA user_version=5"; cmd.ExecuteNonQuery();
        }
        var hash = UpdateService.ComputeSha256(legacy);
        Check("Backup skema 5 bermigrasi pada salinan", new RestoreService().Validate(legacy).IsValid && UpdateService.ComputeSha256(legacy) == hash);

        var output = Environment.GetEnvironmentVariable("HEEPOS_QA_OUTPUT");
        if (!string.IsNullOrEmpty(output))
        {
            Directory.CreateDirectory(output);
            var dialogs = new DialogService(new AuthService(settings), receipt, settings);
            var opnameDialog = new StockOpnameDialog(products.GetAll(), opnames, dialogs, opnames.GetById(conflict.Id));
            RenderInventoryVisual((FrameworkElement)opnameDialog.Content, 956, 592, Path.Combine(output, "opname-draft.png")); opnameDialog.Close();
            var priceDialog = new PriceHistoryDialog(product);
            RenderInventoryVisual((FrameworkElement)priceDialog.Content, 1006, 572, Path.Combine(output, "price-history.png")); priceDialog.Close();
            var paginator = ((IDocumentPaginatorSource)doc).DocumentPaginator; paginator.ComputePageCount();
            using var page = paginator.GetPage(0);
            RenderInventoryVisual(page.Visual, 794, 1123, Path.Combine(output, "purchase-order.png"));
            Check("Pratinjau PO A4 terbentuk", paginator.PageCount >= 1);
        }
    }

    private static void RenderInventoryVisual(Visual visual, int width, int height, string path)
    {
        if (visual is FrameworkElement element) { element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout(); }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
