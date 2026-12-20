using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace SmokeTest;

internal static partial class Program
{
    // Dipindahkan dari Program.cs agar tiap domain test berdiri sendiri.
    private static void TestMemberReversalMigration()
    {
        // The smoke process always uses its own temporary database. Build a genuine
        // schema-2 database from scratch instead of downgrading the full schema:
        // columns with foreign keys cannot be dropped and later ALTER migrations
        // would collide with columns left behind.
        LegacySchema.Create(AppPaths.DatabasePath, 2);
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = AppPaths.DatabasePath, Pooling = false }.ToString()))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key,value) VALUES('test.migration','preserved')";
            cmd.ExecuteNonQuery();
        }
        Db.Initialize();
        using var migrated = Db.Open();
        using var check = migrated.CreateCommand();
        check.CommandText = "SELECT value FROM settings WHERE key='test.migration'";
        Check("Migrasi v2 ke skema terkini mempertahankan data", Db.GetSchemaVersion() == Db.CurrentSchemaVersion &&
            check.ExecuteScalar()?.ToString() == "preserved", "migrasi member");
        check.CommandText = "SELECT COUNT(*) FROM member_sale_reversals";
        Check("Ledger pembalikan tersedia setelah migrasi", Convert.ToInt64(check.ExecuteScalar()) == 0, "ledger awal");
        var migrationBackup = Directory.GetFiles(AppPaths.DataDirectory, "pos-sebelum-update-*.db")
            .OrderByDescending(path => path).FirstOrDefault();
        Check("Migrasi membuat backup database lama terenkripsi", migrationBackup is not null &&
            BackupCrypto.IsEncrypted(migrationBackup), migrationBackup ?? "backup migrasi");
    }

    private static void TestOperatorRoleMigration()
    {
        LegacySchema.Create(AppPaths.DatabasePath, 14);
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = AppPaths.DatabasePath, Pooling = false }.ToString()))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO operators(id,username,name,role,password,active) VALUES
                    (1,'lama','Nonaktif','Pemilik','x',0),(2,'utama','Utama','Pemilik','x',1),
                    (3,'kedua','Kedua','Pemilik','x',1),(4,'kasir','Kasir','Kasir','x',1);
                INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,total,
                    paid_amount,change_amount,payment_method,operator_id)
                VALUES('MIG-1','2026-01-01T00:00:00',1000,0,0,1000,1000,0,'Tunai',3);
                """;
            cmd.ExecuteNonQuery();
        }
        Db.Initialize();
        using var migrated = Db.Open();
        using var check = migrated.CreateCommand();
        check.CommandText = "SELECT group_concat(username||':'||role,',') FROM (SELECT * FROM operators ORDER BY id)";
        var roles = check.ExecuteScalar()?.ToString();
        Check("Migrasi peran menyisakan satu Pemilik aktif", roles == "lama:Admin,utama:Pemilik,kedua:Admin,kasir:Kasir", roles ?? "kosong");
        check.CommandText = "SELECT o.username FROM sales s JOIN operators o ON o.id=s.operator_id WHERE s.number='MIG-1'";
        Check("Migrasi peran mempertahankan kasir pada penjualan", check.ExecuteScalar()?.ToString() == "kedua", "operator_id");
        check.CommandText = "PRAGMA foreign_keys";
        Check("Foreign key aktif kembali setelah migrasi", Convert.ToInt64(check.ExecuteScalar()) == 1, "foreign_keys");
        check.CommandText = "PRAGMA foreign_key_check";
        Check("Tidak ada referensi rusak setelah migrasi", check.ExecuteScalar() is null, "foreign_key_check");
    }

    private static void TestBatchMigration(string temp)
    {
        var baseline = Path.Combine(temp, "batch-baseline.db");
        using (var source = Db.Open())
        using (var dest = Db.OpenKeyed(baseline, Db.DatabaseKeySql!, create: true))
        { source.BackupDatabase(dest); }
        var legacy = Path.Combine(temp, "batch-v3.db");
        LegacySchema.Create(legacy, 3);
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacy + ";Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO products(barcode,name,stock,created_at,updated_at) VALUES('LEGACY-EXCESS','Excess',5,'2001-01-01','2001-01-01');
                INSERT INTO product_batches(product_id,expiry_date,qty_remaining,created_at)
                    VALUES(last_insert_rowid(),'2030-01-01',9,'2001-01-01');
                INSERT INTO products(barcode,name,stock,created_at,updated_at) VALUES('LEGACY-DEFICIT','Deficit',10,'2001-01-01','2001-01-01');
                INSERT INTO product_batches(product_id,expiry_date,qty_remaining,created_at)
                    VALUES(last_insert_rowid(),'2030-01-01',2,'2001-01-01');
                """;
            cmd.ExecuteNonQuery();
        }
        var hash = UpdateService.ComputeSha256(legacy);
        var restore = new RestoreService();
        try
        {
            var result = restore.Restore(legacy);
            Check("Migrasi batch v3 ke v4 tidak mengubah sumber backup", result.Success &&
                Db.GetSchemaVersion() == Db.CurrentSchemaVersion && UpdateService.ComputeSha256(legacy) == hash, result.Message);
            var products = new ProductRepository();
            var excess = products.GetByBarcode("LEGACY-EXCESS")!;
            var deficit = products.GetByBarcode("LEGACY-DEFICIT")!;
            Check("Migrasi membatasi batch berlebih pada stok aktual", excess.Stock == 5 &&
                products.GetBatches(excess.Id).Sum(b => b.QtyRemaining) == 5, "excess");
            var batches = products.GetBatches(deficit.Id);
            Check("Migrasi mengisi kekurangan dengan batch tanpa tanggal", deficit.Stock == 10 &&
                batches.Sum(b => b.QtyRemaining) == 10 && batches.Single(b => b.ExpiryDate is null).QtyRemaining == 8,
                "deficit");
        }
        finally
        {
            var restored = restore.Restore(baseline);
            if (!restored.Success) throw new InvalidOperationException(restored.Message);
        }
    }

    private static void TestCashInvariants()
    {
        var cash = new CashDrawerRepository(); var shift = cash.Open(100_000, "Uji", "Invariant");
        var duplicate = false;
        try
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO cash_shifts(opened_at,opening_cash,status) VALUES('2001-01-01',0,'Open')";
            cmd.ExecuteNonQuery();
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { duplicate = true; }
        Check("Database melarang dua shift terbuka", duplicate, "unique partial index");
        foreach (var movement in new[] { ("in", -1L), ("out", 1L), ("in", 0L), ("sale", 1L) })
        {
            var rejected = false;
            try { cash.AddMovement(shift.Id, movement.Item1, movement.Item2, "Invalid"); } catch (InvalidOperationException) { rejected = true; }
            Check("Mutasi kas invalid ditolak", rejected && cash.GetExpectedCash(shift.Id) == 100_000, movement.ToString());
        }
        cash.AddMovement(shift.Id, "in", 10_000, "Masuk"); cash.AddMovement(shift.Id, "out", -5_000, "Keluar");
        var closed = cash.Close(shift.Id, 105_000, "Tutup");
        Check("Tutup kas memakai saldo dalam transaksi", closed.ExpectedCash == 105_000 && closed.Difference == 0, "close snapshot");
        var closedRejected = false;
        try { cash.AddMovement(shift.Id, "in", 1_000, "Stale"); } catch (InvalidOperationException) { closedRejected = true; }
        Check("Kas tertutup menolak mutasi", closedRejected && cash.GetExpectedCash(shift.Id) == 105_000, "closed movement");
        var product = new Product { Barcode = "CLOSED-SHIFT", Name = "Shift stale", Stock = 1, SellPrice = 1_000, CostPrice = 500 };
        var products = new ProductRepository(); products.Save(product);
        var saleRejected = false;
        try { new SaleRepository().CreateSale(new Sale { ShiftId = shift.Id, Subtotal = 1_000, Total = 1_000, PaidAmount = 1_000,
            Items = { new SaleItem { ProductId = product.Id, Qty = 1, UnitPrice = 1_000, UnitCost = 500, LineTotal = 1_000 } } }); }
        catch (InvalidOperationException) { saleRejected = true; }
        Check("Checkout shift tertutup rollback stok dan batch", saleRejected && products.GetById(product.Id)!.Stock == 1 &&
            products.GetBatches(product.Id).Sum(b => b.QtyRemaining) == 1, "closed checkout");
        var huge = cash.Open(long.MaxValue, "Uji", "Overflow");
        var overflowRejected = false;
        try { cash.AddMovement(huge.Id, "in", 1, "Overflow"); } catch (OverflowException) { overflowRejected = true; }
        Check("Overflow saldo kas rollback mutasi", overflowRejected && cash.GetExpectedCash(huge.Id) == long.MaxValue, "cash overflow");
        cash.Close(huge.Id, long.MaxValue, "Selesai");
        using var gate = new System.Threading.ManualResetEventSlim(false);
        var opens = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            gate.Wait();
            try { cash.Open(0, "Serentak", "Uji race"); return true; }
            catch (InvalidOperationException) { return false; }
        })).ToArray();
        gate.Set(); Task.WaitAll(opens);
        Check("Dua permintaan buka kas serentak hanya satu berhasil", opens.Count(t => t.Result) == 1, "race open");
        cash.Close(cash.GetOpenShift()!.Id, 0, "Selesai race");
        var legacyFile = Path.Combine(AppPaths.DataDirectory, "cash-v4.db");
        LegacySchema.Create(legacyFile, 4);
        var restore = new RestoreService();
        Check("Backup v4 valid lolos migrasi invariant shift", restore.Validate(legacyFile).IsValid, "migration v4");
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + legacyFile + ";Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO cash_shifts(opened_at,opening_cash,status) VALUES('2001-01-01',0,'Open'),('2001-01-01',0,'Open')";
            cmd.ExecuteNonQuery();
        }
        var legacyHash = UpdateService.ComputeSha256(legacyFile);
        var invalid = restore.Validate(legacyFile);
        Check("Migrasi tidak menutup shift lama ganda secara otomatis", !invalid.IsValid && invalid.Message.Contains("shift") &&
            UpdateService.ComputeSha256(legacyFile) == legacyHash && cash.GetOpenShift() is null, invalid.Message);
    }

}
