using System.Globalization;
using System.IO;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>Impor Excel lokal untuk member/pemasok/satuan dan ekspor CSV akuntansi.</summary>
public sealed class LocalDataExchangeService
{
    public static void WriteMemberTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var s = wb.Worksheets.Add("Member");
        string[] headers = ["Kode", "Nama", "Telepon", "Email", "Alamat", "Catatan", "BatasKasbon"];
        for (var i = 0; i < headers.Length; i++) Header(s.Cell(1, i + 1), headers[i]);
        s.Cell(2, 1).Value = "M000101";
        s.Cell(2, 2).Value = "Contoh Member";
        s.Cell(2, 3).Value = "08123456789";
        s.Cell(2, 4).Value = "contoh@email.com";
        s.Cell(2, 7).Value = 500000;
        s.Cell(4, 1).Value = "# Baris berawalan # diabaikan. Kode kosong akan dibuat otomatis. Telepon/kode yang sudah ada akan diperbarui.";
        s.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    public static void WriteSupplierTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var s = wb.Worksheets.Add("Pemasok");
        string[] headers = ["Nama", "Telepon", "Alamat", "Catatan"];
        for (var i = 0; i < headers.Length; i++) Header(s.Cell(1, i + 1), headers[i]);
        s.Cell(2, 1).Value = "Contoh Pemasok";
        s.Cell(2, 2).Value = "021234567";
        s.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    public static void WriteUnitTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var s = wb.Worksheets.Add("Satuan");
        string[] headers = ["BarcodeProduk", "NamaSatuan", "BarcodeSatuan", "Isi", "HargaJual", "Aktif"];
        for (var i = 0; i < headers.Length; i++) Header(s.Cell(1, i + 1), headers[i]);
        s.Cell(2, 1).Value = "8991002101234";
        s.Cell(2, 2).Value = "dus";
        s.Cell(2, 3).Value = "8991002101241";
        s.Cell(2, 4).Value = 12;
        s.Cell(2, 5).Value = 48000;
        s.Cell(2, 6).Value = "Ya";
        s.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    public ImportResult ImportMembers(string path)
    {
        OperatorSession.RequireManager();
        var result = new ImportResult();
        using var wb = new XLWorkbook(path);
        var s = wb.Worksheets.FirstOrDefault() ?? throw new InvalidOperationException("File Excel tidak memiliki worksheet.");
        var headers = ReadHeaders(s);
        int Col(string name) => headers.TryGetValue(Normalize(name), out var c) ? c : -1;
        var nameCol = Col("Nama");
        if (nameCol < 0) throw new InvalidOperationException("Kolom wajib tidak ditemukan: Nama.");
        var last = s.LastRowUsed()?.RowNumber() ?? 1;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var now = Db.Iso(DateTime.Now);
        for (var row = 2; row <= last; row++)
        {
            var name = s.Cell(row, nameCol).GetString().Trim();
            var code = Col("Kode") > 0 ? s.Cell(row, Col("Kode")).GetString().Trim() : "";
            var phone = Col("Telepon") > 0 ? s.Cell(row, Col("Telepon")).GetString().Trim() : "";
            if (name.Length == 0 || name.StartsWith("#")) continue;
            if (phone.Length > 0 && phone.Length < 6) { result.Errors.Add($"Baris {row}: telepon tidak valid."); result.Skipped++; continue; }
            long creditLimit = 0;
            if (Col("BatasKasbon") > 0 && !string.IsNullOrWhiteSpace(s.Cell(row, Col("BatasKasbon")).GetString()) &&
                (!Money.TryParse(s.Cell(row, Col("BatasKasbon")).GetString(), out creditLimit) || creditLimit < 0))
            { result.Errors.Add($"Baris {row}: batas kasbon tidak valid."); result.Skipped++; continue; }
            var email = Col("Email") > 0 ? s.Cell(row, Col("Email")).GetString().Trim() : "";
            var address = Col("Alamat") > 0 ? s.Cell(row, Col("Alamat")).GetString().Trim() : "";
            var note = Col("Catatan") > 0 ? s.Cell(row, Col("Catatan")).GetString().Trim() : "";
            long? existing = null;
            if (code.Length > 0)
            {
                using var find = conn.CreateCommand(); find.Transaction = tx;
                find.CommandText = "SELECT id FROM members WHERE code=$c COLLATE NOCASE";
                find.AddParam("$c", code);
                if (find.ExecuteScalar() is long id) existing = id;
            }
            if (existing is null && phone.Length > 0)
            {
                using var find = conn.CreateCommand(); find.Transaction = tx;
                find.CommandText = "SELECT id FROM members WHERE phone=$p";
                find.AddParam("$p", phone);
                if (find.ExecuteScalar() is long id) existing = id;
            }
            if (existing.HasValue)
            {
                using var update = conn.CreateCommand(); update.Transaction = tx;
                update.CommandText = "UPDATE members SET name=$n,phone=$p,email=$e,address=$a,note=$note,credit_limit=$limit,updated_at=$now WHERE id=$id";
                update.AddParam("$id", existing.Value); update.AddParam("$n", name); update.AddParam("$p", phone);
                update.AddParam("$e", email); update.AddParam("$a", address); update.AddParam("$note", note);
                update.AddParam("$limit", creditLimit); update.AddParam("$now", now);
                update.ExecuteNonQuery();
                result.Updated++;
            }
            else
            {
                using var insert = conn.CreateCommand(); insert.Transaction = tx;
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                insert.CommandText = $"""
                    INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                    VALUES($code,$n,$p,$e,$a,0,0,1,$note,$now,$now,$limit,{uuidExpr});
                    """;
                if (code.Length == 0)
                {
                    insert.CommandText = $"""
                        INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                        VALUES('TMP-'||lower(hex(randomblob(6))),$n,$p,$e,$a,0,0,1,$note,$now,$now,$limit,{uuidExpr});
                        """;
                }
                insert.AddParam("$code", code.ToUpperInvariant()); insert.AddParam("$n", name);
                insert.AddParam("$p", phone); insert.AddParam("$e", email); insert.AddParam("$a", address);
                insert.AddParam("$note", note); insert.AddParam("$now", now); insert.AddParam("$limit", creditLimit);
                try { insert.ExecuteNonQuery(); }
                catch (SqliteException) { result.Errors.Add($"Baris {row}: kode/telepon bentrok dengan data lain."); result.Skipped++; continue; }
                using var idCmd = conn.CreateCommand(); idCmd.Transaction = tx;
                idCmd.CommandText = "SELECT last_insert_rowid()";
                var newId = Convert.ToInt64(idCmd.ExecuteScalar());
                if (code.Length == 0)
                {
                    var newCode = "M" + newId.ToString("000000");
                    using var fix = conn.CreateCommand(); fix.Transaction = tx;
                    fix.CommandText = "UPDATE members SET code=$code WHERE id=$id";
                    fix.AddParam("$code", newCode); fix.AddParam("$id", newId); fix.ExecuteNonQuery();
                }
                result.Added++;
            }
        }
        AuditLog.Write(conn, tx, "member.import", $"{Path.GetFileName(path)}: {result.Added} ditambah, {result.Updated} diperbarui");
        tx.Commit();
        return result;
    }

    public ImportResult ImportSuppliers(string path)
    {
        OperatorSession.RequireManager();
        var result = new ImportResult();
        using var wb = new XLWorkbook(path);
        var s = wb.Worksheets.FirstOrDefault() ?? throw new InvalidOperationException("File Excel tidak memiliki worksheet.");
        var headers = ReadHeaders(s);
        int Col(string name) => headers.TryGetValue(Normalize(name), out var c) ? c : -1;
        var nameCol = Col("Nama");
        if (nameCol < 0) throw new InvalidOperationException("Kolom wajib tidak ditemukan: Nama.");
        var last = s.LastRowUsed()?.RowNumber() ?? 1;
        var repo = new SupplierRepository();
        var existing = repo.GetAll(includeInactive: true).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        for (var row = 2; row <= last; row++)
        {
            var name = s.Cell(row, nameCol).GetString().Trim();
            if (name.Length == 0 || name.StartsWith("#")) continue;
            var phone = Col("Telepon") > 0 ? s.Cell(row, Col("Telepon")).GetString().Trim() : "";
            var address = Col("Alamat") > 0 ? s.Cell(row, Col("Alamat")).GetString().Trim() : "";
            var note = Col("Catatan") > 0 ? s.Cell(row, Col("Catatan")).GetString().Trim() : "";
            try
            {
                if (existing.TryGetValue(name, out var current))
                {
                    current.Phone = phone; current.Address = address; current.Note = note;
                    repo.Save(current); result.Updated++;
                }
                else
                {
                    var supplier = new Supplier { Name = name, Phone = phone, Address = address, Note = note };
                    repo.Save(supplier); existing[name] = supplier; result.Added++;
                }
            }
            catch (Exception ex) { result.Errors.Add($"Baris {row}: {ex.Message}"); result.Skipped++; }
        }
        return result;
    }

    public ImportResult ImportUnits(string path)
    {
        OperatorSession.RequireManager();
        var result = new ImportResult();
        using var wb = new XLWorkbook(path);
        var s = wb.Worksheets.FirstOrDefault() ?? throw new InvalidOperationException("File Excel tidak memiliki worksheet.");
        var headers = ReadHeaders(s);
        int Col(string name) => headers.TryGetValue(Normalize(name), out var c) ? c : -1;
        var barcodeCol = Col("BarcodeProduk");
        var nameCol = Col("NamaSatuan");
        var factorCol = Col("Isi");
        var priceCol = Col("HargaJual");
        if (barcodeCol < 0 || nameCol < 0 || factorCol < 0 || priceCol < 0)
            throw new InvalidOperationException("Kolom wajib: BarcodeProduk, NamaSatuan, Isi, HargaJual.");
        var last = s.LastRowUsed()?.RowNumber() ?? 1;
        var products = new ProductRepository();
        var units = new ProductUnitRepository();
        for (var row = 2; row <= last; row++)
        {
            var barcode = s.Cell(row, barcodeCol).GetString().Trim();
            var unitName = s.Cell(row, nameCol).GetString().Trim();
            if (barcode.Length == 0 || barcode.StartsWith("#")) continue;
            if (unitName.Length == 0 || !Money.TryParse(s.Cell(row, factorCol).GetString(), out var factor) || factor < 1 ||
                !Money.TryParse(s.Cell(row, priceCol).GetString(), out var price) || price < 0)
            { result.Errors.Add($"Baris {row}: satuan/isi/harga tidak valid."); result.Skipped++; continue; }
            try
            {
                var product = products.GetByBarcode(barcode, includeInactive: true);
                if (product is null) { result.Errors.Add($"Baris {row}: barcode produk {barcode} tidak ditemukan."); result.Skipped++; continue; }
                var existing = units.GetAll(product.Id, includeInactive: true)
                    .FirstOrDefault(u => u.Name.Equals(unitName, StringComparison.OrdinalIgnoreCase));
                var unit = new ProductUnit
                {
                    Id = existing?.Id ?? 0, ProductId = product.Id, Name = unitName,
                    Barcode = Col("BarcodeSatuan") > 0 ? s.Cell(row, Col("BarcodeSatuan")).GetString().Trim() : existing?.Barcode ?? "",
                    Factor = factor, SellPrice = price,
                    IsActive = Col("Aktif") <= 0 || IsYes(s.Cell(row, Col("Aktif")).GetString())
                };
                units.Save(unit);
                if (existing is null) result.Added++; else result.Updated++;
            }
            catch (Exception ex) { result.Errors.Add($"Baris {row}: {ex.Message}"); result.Skipped++; }
        }
        return result;
    }

    public List<string> ExportAccountingCsv(string folder, DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        using var conn = Db.Open();
        var fromIso = Db.Iso(from.Date); var toIso = Db.Iso(to.Date.AddDays(1));
        files.Add(WriteCsv(Path.Combine(folder, "penjualan.csv"),
            ["Nomor", "Tanggal", "Status", "Metode", "Subtotal", "DiskonItem", "DiskonTransaksi", "DiskonMember", "DiskonTier", "DiskonVoucher", "Pajak", "Pembulatan", "Total", "Biaya", "LabaKotor", "Operator"],
            conn, """
                SELECT number, created_at, status, payment_method, subtotal, item_discount_total, transaction_discount,
                       member_discount, tier_discount, voucher_discount, tax_amount, rounding, total, cost_total,
                       total - tax_amount - cost_total, operator_name
                FROM sales WHERE created_at>=$from AND created_at<$to ORDER BY id
                """, fromIso, toIso));
        files.Add(WriteCsv(Path.Combine(folder, "pembayaran.csv"),
            ["Nomor", "Tanggal", "Metode", "Jumlah", "Detail"],
            conn, """
                SELECT s.number, s.created_at, p.method, p.amount, p.detail
                FROM sale_payments p JOIN sales s ON s.id=p.sale_id
                WHERE s.created_at>=$from AND s.created_at<$to ORDER BY s.id, p.id
                """, fromIso, toIso));
        files.Add(WriteCsv(Path.Combine(folder, "pembelian.csv"),
            ["Nomor", "Tanggal", "Pemasok", "Total", "Status"],
            conn, """
                SELECT po.number, po.order_date, s.name, po.total, po.status
                FROM purchase_orders po JOIN suppliers s ON s.id=po.supplier_id
                WHERE po.order_date>=$from AND po.order_date<$to ORDER BY po.id
                """, fromIso, toIso));
        files.Add(WriteCsv(Path.Combine(folder, "biaya.csv"),
            ["Tanggal", "Kategori", "Metode", "Nominal", "Referensi", "Catatan"],
            conn, """
                SELECT created_at, category, method, amount, reference, note
                FROM operating_expenses WHERE created_at>=$from AND created_at<$to ORDER BY id
                """, fromIso, toIso));
        files.Add(WriteCsv(Path.Combine(folder, "kas.csv"),
            ["Waktu", "Shift", "Jenis", "Nominal", "Catatan"],
            conn, """
                SELECT created_at, shift_id, type, amount, note
                FROM cash_movements WHERE created_at>=$from AND created_at<$to ORDER BY id
                """, fromIso, toIso));
        new SettingsRepository().AddAudit("export.csv", $"{files.Count} file CSV akuntansi {from:yyyy-MM-dd} s/d {to:yyyy-MM-dd}");
        return files;
    }

    public static void WriteCatalogTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var products = wb.Worksheets.Add("Produk");
        string[] productHeaders =
        {
            "Barcode", "Nama", "Kategori", "Satuan", "HargaBeli", "HargaJual",
            "Stok", "StokMinimum", "LacakKadaluwarsa", "PLU"
        };
        for (var i = 0; i < productHeaders.Length; i++) Header(products.Cell(1, i + 1), productHeaders[i]);
        products.Cell(2, 1).Value = "8991002101234";
        products.Cell(2, 2).Value = "Contoh Produk";
        products.Cell(2, 3).Value = "Makanan";
        products.Cell(2, 4).Value = "pcs";
        products.Cell(2, 5).Value = 3000;
        products.Cell(2, 6).Value = 4000;
        products.Cell(2, 7).Value = 20;
        products.Cell(2, 8).Value = 5;
        products.Cell(2, 9).Value = "Tidak";
        products.Columns().AdjustToContents();

        var units = wb.Worksheets.Add("Satuan");
        string[] unitHeaders = ["BarcodeProduk", "NamaSatuan", "BarcodeSatuan", "Isi", "HargaJual", "Aktif"];
        for (var i = 0; i < unitHeaders.Length; i++) Header(units.Cell(1, i + 1), unitHeaders[i]);
        units.Cell(2, 1).Value = "8991002101234";
        units.Cell(2, 2).Value = "dus";
        units.Cell(2, 3).Value = "8991002101241";
        units.Cell(2, 4).Value = 12;
        units.Cell(2, 5).Value = 48000;
        units.Cell(2, 6).Value = "Ya";
        units.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    /// <summary>Impor katalog multi-sheet: sheet Produk lalu sheet Satuan (jika ada).</summary>
    public ImportResult ImportCatalog(string path)
    {
        OperatorSession.RequireManager();
        var combined = new ImportResult();
        var tempDir = Path.Combine(Path.GetTempPath(), "heepos-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var sheetName in new[] { "Produk", "Satuan" })
            {
                var temp = Path.Combine(tempDir, sheetName + ".xlsx");
                using var wb = new XLWorkbook(path);
                var sheet = wb.Worksheets.FirstOrDefault(w => w.Name.Equals(sheetName, StringComparison.OrdinalIgnoreCase));
                if (sheet is null) continue;
                foreach (var other in wb.Worksheets.Where(w => !ReferenceEquals(w, sheet)).ToList()) other.Delete();
                wb.SaveAs(temp);
                var result = sheetName == "Produk"
                    ? new ExcelService(new ProductRepository()).Import(temp)
                    : ImportUnits(temp);
                combined.Added += result.Added; combined.Updated += result.Updated; combined.Skipped += result.Skipped;
                combined.Errors.AddRange(result.Errors); combined.Notes.AddRange(result.Notes);
            }
            if (combined.Added == 0 && combined.Updated == 0 && combined.Skipped == 0)
                throw new InvalidOperationException("Sheet Produk atau Satuan tidak ditemukan di file katalog.");
            return combined;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch (IOException) { }
        }
    }

    public void ExportSalesHistory(string path, DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
        var fromIso = Db.Iso(from.Date);
        var toIso = Db.Iso(to.Date.AddDays(1));
        using var conn = Db.Open();
        using var wb = new XLWorkbook();
        var sales = wb.Worksheets.Add("Penjualan");
        string[] salesHeaders =
        {
            "Nomor", "Tanggal", "Status", "Metode", "Subtotal", "DiskonItem", "DiskonTransaksi", "DiskonMember",
            "DiskonTier", "DiskonPromo", "DiskonVoucher", "Pajak", "Pembulatan", "Total", "Biaya", "LabaKotor", "Operator"
        };
        for (var i = 0; i < salesHeaders.Length; i++) Header(sales.Cell(1, i + 1), salesHeaders[i]);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT number,created_at,status,payment_method,subtotal,item_discount_total,transaction_discount,
                       member_discount,tier_discount,promo_discount,voucher_discount,tax_amount,rounding,total,
                       cost_total,total-tax_amount-cost_total,operator_name
                FROM sales WHERE created_at>=$from AND created_at<$to ORDER BY id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            var row = 2;
            while (r.Read())
            {
                for (var col = 0; col < 17; col++)
                {
                    var cell = sales.Cell(row, col + 1);
                    if (r.IsDBNull(col)) cell.Value = "";
                    else if (r.GetFieldType(col) == typeof(long)) cell.Value = r.GetInt64(col);
                    else cell.Value = r.GetValue(col)?.ToString() ?? "";
                }
                row++;
            }
        }
        var items = wb.Worksheets.Add("Item");
        string[] itemHeaders = ["Nomor", "Tanggal", "Produk", "Qty", "Satuan", "Harga", "Diskon", "Total", "HPP", "Laba"];
        for (var i = 0; i < itemHeaders.Length; i++) Header(items.Cell(1, i + 1), itemHeaders[i]);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.number,s.created_at,si.name,si.qty,si.unit_name,si.unit_price,si.discount_amount,si.line_total,
                       si.unit_cost*si.qty,si.line_total-(si.unit_cost*si.qty)
                FROM sale_items si JOIN sales s ON s.id=si.sale_id
                WHERE s.created_at>=$from AND s.created_at<$to ORDER BY s.id, si.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            var row = 2;
            while (r.Read())
            {
                items.Cell(row, 1).Value = r.GetString(0);
                items.Cell(row, 2).Value = r.GetString(1);
                items.Cell(row, 3).Value = r.GetString(2);
                items.Cell(row, 4).Value = r.GetInt64(3);
                items.Cell(row, 5).Value = r.GetString(4);
                items.Cell(row, 6).Value = r.GetInt64(5);
                items.Cell(row, 7).Value = r.GetInt64(6);
                items.Cell(row, 8).Value = r.GetInt64(7);
                items.Cell(row, 9).Value = r.GetInt64(8);
                items.Cell(row, 10).Value = r.GetInt64(9);
                row++;
            }
        }
        var payments = wb.Worksheets.Add("Pembayaran");
        string[] paymentHeaders = ["Nomor", "Tanggal", "Metode", "Jumlah", "Detail"];
        for (var i = 0; i < paymentHeaders.Length; i++) Header(payments.Cell(1, i + 1), paymentHeaders[i]);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.number,s.created_at,p.method,p.amount,p.detail
                FROM sale_payments p JOIN sales s ON s.id=p.sale_id
                WHERE s.created_at>=$from AND s.created_at<$to ORDER BY s.id, p.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            var row = 2;
            while (r.Read())
            {
                payments.Cell(row, 1).Value = r.GetString(0);
                payments.Cell(row, 2).Value = r.GetString(1);
                payments.Cell(row, 3).Value = r.GetString(2);
                payments.Cell(row, 4).Value = r.GetInt64(3);
                payments.Cell(row, 5).Value = r.GetString(4);
                row++;
            }
        }
        foreach (var sheet in new[] { sales, items, payments }) sheet.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    private static string WriteCsv(string path, string[] headers, SqliteConnection conn, string sql,
        string fromIso, string toIso)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var values = new string[reader.FieldCount];
            for (var i = 0; i < values.Length; i++)
                values[i] = reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "";
            sb.AppendLine(string.Join(",", values.Select(Escape)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private static string Escape(string value)
        => value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static void Header(IXLCell cell, string text)
    {
        cell.Value = text;
        cell.Style.Font.Bold = true;
        cell.Style.Fill.BackgroundColor = XLColor.LightGray;
    }

    private static Dictionary<string, int> ReadHeaders(IXLWorksheet sheet)
    {
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in sheet.Row(1).CellsUsed())
        {
            var key = Normalize(cell.GetString());
            if (key.Length > 0) headers[key] = cell.Address.ColumnNumber;
        }
        return headers;
    }

    private static string Normalize(string header)
        => new(header.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static bool IsYes(string text)
        => text.Trim().ToLowerInvariant() is "ya" or "y" or "1" or "true" or "yes";
}
