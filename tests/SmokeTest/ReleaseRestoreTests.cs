using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace SmokeTest;

// Creates synthetic fixtures for the installer VM tests and exercises the shared
// restore engine. This does not claim to execute the packaged installer/helper.
internal static class ReleaseRestoreTests
{
    private static readonly List<object> Results = [];
    private static int _failures;
    private static readonly string[] BusinessTables = ["products", "categories", "product_batches",
        "stock_movements", "sales", "sale_items", "sale_payments", "members", "cash_shifts",
        "cash_movements", "settings"];

    public static int Run(string outputDirectory)
    {
        if (!Path.IsPathFullyQualified(outputDirectory))
            throw new ArgumentException("Folder hasil harus berupa path absolut baru.");
        var root = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(root) || File.Exists(root))
            throw new ArgumentException("Gunakan folder hasil baru agar data lama tidak tertimpa.");
        Directory.CreateDirectory(root);
        var data = Path.Combine(root, "active-test-data");
        Environment.SetEnvironmentVariable("HEEPOS_DATA", data);
        var fixtures = Path.Combine(root, "fixtures");
        Directory.CreateDirectory(fixtures);
        try
        {
            Db.Initialize();
            Seed(root);
            var baseline = Path.Combine(fixtures, $"valid-v{Db.CurrentSchemaVersion}.db");
            using (var source = Db.Open())
            using (var destination = Open(baseline, create: true))
                source.BackupDatabase(destination);

            for (var version = 2; version < Db.CurrentSchemaVersion; version++)
            {
                // Build a genuine legacy schema and copy the common data instead of
                // downgrading a full-schema copy: newer columns with foreign keys cannot
                // be dropped and leftover triggers/tables make the backup invalid.
                LegacySchema.CreateFromDatabase(Path.Combine(fixtures, $"valid-v{version}.db"), version, baseline);
            }
            Candidate(baseline, Path.Combine(fixtures, "missing-table.db"), "DROP TABLE member_sale_reversals;");
            Candidate(baseline, Path.Combine(fixtures, "future-schema.db"), "PRAGMA user_version=999;");
            Candidate(baseline, Path.Combine(fixtures, "foreign-key.db"), "UPDATE sale_items SET sale_id=-999;");
            Candidate(Path.Combine(fixtures, "valid-v4.db"), Path.Combine(fixtures, "double-shift-v4.db"),
                "INSERT INTO cash_shifts(opened_at,opened_by,opening_cash,status) VALUES('2026-11-10','QA second',50000,'Open');");
            File.WriteAllText(Path.Combine(fixtures, "not-sqlite.db"), "Synthetic invalid backup, not a database.");
            // Kunci sintetis ikut fixture dalam bentuk mentah portabel agar restore di akun
            // lain dapat memakai /RESTOREKEY; backup.key lokal di folder data terlindungi DPAPI.
            var rawFixtureKey = BackupCrypto.ReadRawKey();
            const string encryptedKeyPassword = "Sandi-fixture-uji-123";
            try
            {
                File.WriteAllBytes(Path.Combine(fixtures, "backup.key"), rawFixtureKey);
                BackupKeyEncryption.EncryptKeyFile(Path.Combine(fixtures, "backup.key.terkunci"),
                    rawFixtureKey, encryptedKeyPassword);
            }
            finally { CryptographicOperations.ZeroMemory(rawFixtureKey); }
            var hashes = Directory.GetFiles(fixtures).ToDictionary(path => Path.GetFileName(path), Hash);
            File.WriteAllText(Path.Combine(fixtures, "fixtures.json"), JsonSerializer.Serialize(new
            {
                synthetic = true, schema = Db.CurrentSchemaVersion, sha256 = hashes,
                encryptedKeyPassword,
                description = "Generated schema fixtures, not backups produced by historical binaries."
            }, new JsonSerializerOptions { WriteIndented = true }));

            var service = new RestoreService();
            var expected = Snapshot(baseline);
            for (var version = 2; version <= Db.CurrentSchemaVersion; version++)
            {
                var source = Path.Combine(fixtures, $"valid-v{version}.db");
                var original = Hash(source);
                var validated = service.Validate(source);
                Check($"v{version}: validasi salinan", validated.IsValid && validated.SchemaVersion == version && Hash(source) == original);
                // Distinguish the old database from the incoming snapshot, so backup
                // retention is checked against actual pre-restore business content.
                using (var current = Db.Open()) Execute(current, $"UPDATE products SET name='Sebelum restore v{version}' WHERE id=1;");
                var old = Snapshot(AppPaths.DatabasePath);
                var restored = service.Restore(source);
                Check($"v{version}: restore berhasil", restored.Success, restored.Message);
                if (!restored.Success) continue;
                var versionColumns = ColumnsAt(version);
                Check($"v{version}: transaksi/stok/member/kas/pengaturan utuh",
                    Snapshot(AppPaths.DatabasePath, columns: versionColumns) == Snapshot(baseline, columns: versionColumns));
                Check($"v{version}: database lama dicadangkan utuh", Snapshot(Path.Combine(restored.BackupFolder, "pos.db")) == old);
                Check($"v{version}: skema dan integritas", Db.GetSchemaVersion() == Db.CurrentSchemaVersion && Db.CheckIntegrity().Ok && ForeignKeysOk());
                if (version == Db.CurrentSchemaVersion)
                    Check("Skema terkini: riwayat harga, draf dan poin tetap utuh", Snapshot(AppPaths.DatabasePath, true) == Snapshot(baseline, true));
                else if (version < 6)
                {
                    using var migrated = Db.Open();
                    Check($"v{version}: saldo awal harga migrasi tersedia", Convert.ToInt64(Scalar(migrated, "SELECT COUNT(*) FROM product_price_history WHERE kind='Baseline'")) == 1);
                }
                if(version < 7)
                {
                    using var migratedPoints = Db.Open();
                    Check($"v{version}: saldo awal poin migrasi sesuai member", Convert.ToInt64(Scalar(migratedPoints, "SELECT COUNT(*) FROM member_point_history h JOIN members m ON m.id=h.member_id WHERE h.kind='Saldo awal migrasi' AND h.balance=m.points")) == 1);
                }
                Check($"v{version}: sumber tidak berubah", Hash(source) == original);
                using var audit = Db.Open();
                Check($"v{version}: audit pemulihan", Convert.ToInt64(Scalar(audit, "SELECT COUNT(*) FROM audit_logs WHERE action='restore.success'")) == 1);
            }

            foreach (var name in new[] { "not-sqlite.db", "missing-table.db", "future-schema.db", "foreign-key.db", "double-shift-v4.db", "missing.db" })
            {
                var source = Path.Combine(fixtures, name);
                var before = Snapshot(AppPaths.DatabasePath);
                var backups = Directory.GetDirectories(data, "sebelum-restore-*").Length;
                var sourceHash = File.Exists(source) ? Hash(source) : "missing";
                var result = service.Restore(source);
                Check($"Invalid {name}: ditolak tanpa mengubah data/cadangan", !result.Success &&
                    !service.Validate(source).IsValid && Snapshot(AppPaths.DatabasePath) == before &&
                    Directory.GetDirectories(data, "sebelum-restore-*").Length == backups &&
                    (File.Exists(source) ? Hash(source) : "missing") == sourceHash, result.Message);
            }

            var beforeLocked = Snapshot(AppPaths.DatabasePath);
            using (var lease = Db.Open())
                Check("Koneksi aktif menolak restore", !service.Restore(baseline).Success);
            using (var handle = new FileStream(AppPaths.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Check("File terkunci menolak restore", !service.Restore(baseline).Success);
            Check("Penolakan lock mempertahankan data", Snapshot(AppPaths.DatabasePath) == beforeLocked);
            Check("Restore dapat dicoba ulang setelah lock dilepas", service.Restore(baseline).Success && Snapshot(AppPaths.DatabasePath) == expected);

            // Simulate a failed destination without exhausting the host disk or changing ACLs.
            var metadata = Path.Combine(data, "restore-info.txt");
            File.Delete(metadata);
            Directory.CreateDirectory(metadata);
            var committed = service.Restore(baseline);
            Check("Gagal menulis metadata setelah commit tetap sukses", committed.Success && Snapshot(AppPaths.DatabasePath) == expected);
            Directory.Delete(metadata);
            Check("Tidak ada staging tertinggal", Directory.GetFiles(data, "restore-*.tmp*").Length == 0);

            var report = Path.Combine(root, "report path with spaces.txt");
            var sourceWithSpaces = Path.Combine(fixtures, "backup dengan spasi.db");
            File.Copy(baseline, sourceWithSpaces);
            Check("Protokol installer: path dengan spasi", RestoreCommand.Run(["restore", sourceWithSpaces, data, report]) == 0 &&
                File.ReadAllText(report).Contains("Cadangan data lama:") && Snapshot(AppPaths.DatabasePath) == expected);
            // A report failure after replacement cannot turn a committed restore into failure.
            Check("Protokol installer: report gagal setelah commit", RestoreCommand.Run(["restore", baseline, data, root]) == 0 &&
                Snapshot(AppPaths.DatabasePath) == expected);
            Check("Protokol installer: argumen relatif ditolak", RestoreCommand.Run(["restore", "relative.db", data, report]) == 2);
            var encryptedKeyFixture = Path.Combine(fixtures, "backup.key.terkunci");
            var passwordFile = Path.Combine(root, "fixture-key-password.txt");
            File.WriteAllText(passwordFile, encryptedKeyPassword);
            Check("Protokol installer: validasi kunci terenkripsi dengan kata sandi",
                RestoreCommand.Run(["validate", baseline, data, report, encryptedKeyFixture, passwordFile]) == 0 &&
                File.ReadAllText(report).Contains("valid", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Check("Matriks selesai tanpa exception", false, ex.ToString());
        }
        File.WriteAllText(Path.Combine(root, "restore-results.json"), JsonSerializer.Serialize(new
        {
            executedAtUtc = DateTime.UtcNow, os = Environment.OSVersion.ToString(),
            mode = "Shared restore engine in smoke runner; no packaged executable or installer execution",
            failures = _failures, checks = Results,
            limitations = new[] { "Not a clean VM test", "No physical power loss, disk-full or USB disconnect", "Historical schemas are synthetic fixtures" }
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Matriks restore: {Results.Count} pemeriksaan, {_failures} gagal. Hasil: {root}");
        return _failures == 0 ? 0 : 1;
    }

    private static void Seed(string root)
    {
        var settings = new SettingsRepository();
        settings.StoreName = "QA sintetis — bukan data toko";
        settings.BackupFolder = Path.Combine(root, "backup-only-for-qa");
        settings.Set("backup.interval_minutes", "15");
        var member = new Member { Name = "Member QA", Points = 20, TotalSpend = 200_000 };
        new MemberRepository().Save(member);
        var product = new Product { Barcode = "QA-RESTORE", Name = "Produk QA", CostPrice = 4000, SellPrice = 6000, Stock = 20 };
        new ProductRepository().Save(product);
        var cash = new CashDrawerRepository();
        var shift = cash.Open(100_000, "Operator QA", "Synthetic restore test");
        cash.AddMovement(shift.Id, "in", 20_000, "Modal tambahan QA");
        new SaleRepository().CreateSale(new Sale
        {
            Subtotal = 12_000, Total = 12_000, PaidAmount = 20_000, PaymentMethod = "Tunai",
            MemberId = member.Id, MemberName = member.Name, PointsEarned = 1, ShiftId = shift.Id,
            Items = [new SaleItem { ProductId = product.Id, Barcode = product.Barcode, Name = product.Name,
                Qty = 2, UnitPrice = 6000, UnitCost = 4000, LineTotal = 12_000 }]
        });
        var draft = new StockOpname { Note = "Draf untuk uji restore", Items = [new()
            { ProductId = product.Id, SystemStock = 18, PhysicalStock = 17 }] };
        new StockOpnameRepository().SaveDraft(draft);
    }

    private static SqliteConnection Open(string path, bool create = false)
        => create
            ? Db.OpenKeyed(path, Db.DatabaseKeySql!, create: true)
            : Db.OpenFile(path, readWrite: true);

    private static void Candidate(string baseline, string path, string sql)
    {
        File.Copy(baseline, path);
        using var connection = Open(path);
        Execute(connection, "PRAGMA foreign_keys=OFF;" + sql);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar();
    }

    private static bool ForeignKeysOk()
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand(); command.CommandText = "PRAGMA foreign_key_check";
        using var reader = command.ExecuteReader(); return !reader.Read();
    }

    private static Dictionary<string, string[]> ColumnsAt(int version)
    {
        var temp = Path.Combine(Path.GetTempPath(), "heepos-cols-" + Guid.NewGuid().ToString("N") + ".db");
        LegacySchema.Create(temp, version);
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        using (var connection = Open(temp))
        {
            var tables = new List<string>();
            using (var list = connection.CreateCommand())
            {
                list.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
                using var reader = list.ExecuteReader();
                while (reader.Read()) tables.Add(reader.GetString(0));
            }
            foreach (var table in tables)
            {
                using var columns = connection.CreateCommand();
                columns.CommandText = "SELECT name FROM pragma_table_info($t)";
                columns.Parameters.AddWithValue("$t", table);
                var names = new List<string>();
                using var reader = columns.ExecuteReader();
                while (reader.Read()) names.Add(reader.GetString(0));
                map[table] = names.ToArray();
            }
        }
        LegacySchema.DeleteFiles(temp);
        return map;
    }

    private static string Snapshot(string path, bool inventoryOnly = false,
        IReadOnlyDictionary<string, string[]>? columns = null)
    {
        using var connection = Open(path);
        var tables = new Dictionary<string, List<object[]>>();
        foreach (var table in inventoryOnly ? new[] { "product_price_history", "stock_opnames", "stock_opname_items", "member_point_history" } : BusinessTables)
        {
            var columnList = columns is not null && columns.TryGetValue(table, out var selected)
                ? string.Join(",", selected.Select(c => "\"" + c.Replace("\"", "\"\"") + "\""))
                : "*";
            using var command = connection.CreateCommand(); command.CommandText = $"SELECT {columnList} FROM {table} ORDER BY 1";
            using var reader = command.ExecuteReader();
            var rows = new List<object[]>();
            while (reader.Read())
            {
                var values = new object[reader.FieldCount]; reader.GetValues(values); rows.Add(values);
            }
            tables[table] = rows;
        }
        return JsonSerializer.Serialize(tables);
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static void Check(string name, bool passed, string detail = "")
    {
        Results.Add(new { name, status = passed ? "PASS" : "FAIL", detail });
        if (!passed) _failures++;
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}{(passed ? "" : ": " + detail)}");
    }
}
