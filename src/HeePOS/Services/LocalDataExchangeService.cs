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
        var codeCol = Col("Kode");
        var phoneCol = Col("Telepon");
        var emailCol = Col("Email");
        var addressCol = Col("Alamat");
        var noteCol = Col("Catatan");
        var creditCol = Col("BatasKasbon");
        var last = s.LastRowUsed()?.RowNumber() ?? 1;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var now = Db.Iso(DateTime.Now);
        for (var row = 2; row <= last; row++)
        {
            var name = s.Cell(row, nameCol).GetString().Trim();
            var code = codeCol > 0 ? s.Cell(row, codeCol).GetString().Trim() : "";
            var phone = phoneCol > 0 ? s.Cell(row, phoneCol).GetString().Trim() : "";
            if (name.Length == 0 || name.StartsWith("#")) continue;
            if (phone.Length > 0 && phone.Length < 6) { result.Errors.Add($"Baris {row}: telepon tidak valid."); result.Skipped++; continue; }
            long creditLimit = 0;
            var creditProvided = false;
            if (creditCol > 0 && !string.IsNullOrWhiteSpace(s.Cell(row, creditCol).GetString()))
            {
                creditProvided = true;
                if (!Money.TryParse(s.Cell(row, creditCol).GetString(), out creditLimit) || creditLimit < 0)
                { result.Errors.Add($"Baris {row}: batas kasbon tidak valid."); result.Skipped++; continue; }
            }
            var email = emailCol > 0 ? s.Cell(row, emailCol).GetString().Trim() : "";
            var address = addressCol > 0 ? s.Cell(row, addressCol).GetString().Trim() : "";
            var note = noteCol > 0 ? s.Cell(row, noteCol).GetString().Trim() : "";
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
                var sets = new List<string> { "name=$n", "updated_at=$now" };
                update.AddParam("$id", existing.Value);
                update.AddParam("$n", name);
                update.AddParam("$now", now);
                if (phone.Length > 0) { sets.Add("phone=$p"); update.AddParam("$p", phone); }
                if (email.Length > 0) { sets.Add("email=$e"); update.AddParam("$e", email); }
                if (address.Length > 0) { sets.Add("address=$a"); update.AddParam("$a", address); }
                if (note.Length > 0) { sets.Add("note=$note"); update.AddParam("$note", note); }
                if (creditProvided) { sets.Add("credit_limit=$limit"); update.AddParam("$limit", creditLimit); }
                update.CommandText = "UPDATE members SET " + string.Join(", ", sets) + " WHERE id=$id";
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
        var phoneCol = Col("Telepon");
        var addressCol = Col("Alamat");
        var noteCol = Col("Catatan");
        var last = s.LastRowUsed()?.RowNumber() ?? 1;
        var repo = new SupplierRepository();
        var existing = repo.GetAll(includeInactive: true).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        for (var row = 2; row <= last; row++)
        {
            var name = s.Cell(row, nameCol).GetString().Trim();
            if (name.Length == 0 || name.StartsWith("#")) continue;
            var phone = phoneCol > 0 ? s.Cell(row, phoneCol).GetString().Trim() : "";
            var address = addressCol > 0 ? s.Cell(row, addressCol).GetString().Trim() : "";
            var note = noteCol > 0 ? s.Cell(row, noteCol).GetString().Trim() : "";
            try
            {
                if (existing.TryGetValue(name, out var current))
                {
                    if (phone.Length > 0) current.Phone = phone;
                    if (address.Length > 0) current.Address = address;
                    if (note.Length > 0) current.Note = note;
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
        var unitBarcodeCol = Col("BarcodeSatuan");
        var activeCol = Col("Aktif");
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
                var fileBarcode = unitBarcodeCol > 0 ? s.Cell(row, unitBarcodeCol).GetString().Trim() : "";
                var activeText = activeCol > 0 ? s.Cell(row, activeCol).GetString().Trim() : "";
                var unit = new ProductUnit
                {
                    Id = existing?.Id ?? 0, ProductId = product.Id, Name = unitName,
                    Barcode = existing is not null && fileBarcode.Length == 0 ? existing.Barcode : fileBarcode,
                    Factor = factor, SellPrice = price,
                    IsActive = activeText.Length > 0 ? IsYes(activeText) : existing?.IsActive ?? true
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
                    else cell.Value = SpreadsheetText.Safe(r.GetValue(col)?.ToString());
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
                items.Cell(row, 1).Value = SpreadsheetText.Safe(r.GetString(0));
                items.Cell(row, 2).Value = SpreadsheetText.Safe(r.GetString(1));
                items.Cell(row, 3).Value = SpreadsheetText.Safe(r.GetString(2));
                items.Cell(row, 4).Value = r.GetInt64(3);
                items.Cell(row, 5).Value = SpreadsheetText.Safe(r.GetString(4));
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
                payments.Cell(row, 1).Value = SpreadsheetText.Safe(r.GetString(0));
                payments.Cell(row, 2).Value = SpreadsheetText.Safe(r.GetString(1));
                payments.Cell(row, 3).Value = SpreadsheetText.Safe(r.GetString(2));
                payments.Cell(row, 4).Value = r.GetInt64(3);
                payments.Cell(row, 5).Value = SpreadsheetText.Safe(r.GetString(4));
                row++;
            }
        }
        foreach (var sheet in new[] { sales, items, payments }) sheet.Columns().AdjustToContents();
        wb.SaveAs(path);
    }

    private List<(string Date, string Number, string Account, long Debit, long Credit, string Note)> BuildGeneralLedgerRows(DateTime from, DateTime to)
    {
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
        var fromIso = Db.Iso(from.Date);
        var toIso = Db.Iso(to.Date.AddDays(1));
        var rows = new List<(string Date, string Number, string Account, long Debit, long Credit, string Note)>();
        using var conn = Db.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.id,s.number,s.created_at,s.total,s.paid_amount,s.change_amount,s.payment_method,
                       s.item_discount_total+s.transaction_discount+s.member_discount+s.tier_discount+s.promo_discount+s.voucher_discount+s.rounding,
                       s.cost_total
                FROM sales s WHERE s.status='Completed' AND s.created_at>=$from AND s.created_at<$to ORDER BY s.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            var sales = new List<(long Id, string Number, string Date, long Total, long Paid, long Change, string Method, long Discounts, long Cost)>();
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    sales.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5), r.GetString(6), r.GetInt64(7), r.GetInt64(8)));
            foreach (var sale in sales)
            {
                var payments = new List<(string Method, long Amount)>();
                using (var pay = conn.CreateCommand())
                {
                    pay.CommandText = "SELECT method,SUM(amount) FROM sale_payments WHERE sale_id=$id GROUP BY method";
                    pay.AddParam("$id", sale.Id);
                    using var pr = pay.ExecuteReader();
                    while (pr.Read()) payments.Add((pr.GetString(0), pr.GetInt64(1)));
                }
                if (payments.Count == 0) payments.Add((sale.Method, sale.Paid));
                foreach (var payment in payments)
                {
                    var amount = payment.Method == "Tunai" ? Math.Max(0, payment.Amount - sale.Change) : payment.Amount;
                    if (amount <= 0) continue;
                    var account = payment.Method switch
                    {
                        "Tunai" => "Kas",
                        "QRIS" => "Bank QRIS",
                        "Transfer" => "Bank Transfer",
                        "Kasbon" => "Piutang Kasbon",
                        "Gift Card" => "Gift Card",
                        _ => "Pembayaran Lain"
                    };
                    rows.Add((sale.Date, sale.Number, account, amount, 0, $"Pembayaran {payment.Method}"));
                }
                if (sale.Discounts > 0)
                    rows.Add((sale.Date, sale.Number, "Diskon Penjualan", sale.Discounts, 0, "Diskon/pembulatan penjualan"));
                if (sale.Cost > 0)
                {
                    rows.Add((sale.Date, sale.Number, "Harga Pokok Penjualan", sale.Cost, 0, "HPP penjualan"));
                    rows.Add((sale.Date, sale.Number, "Persediaan", 0, sale.Cost, "Pengurangan persediaan"));
                }
                rows.Add((sale.Date, sale.Number, "Penjualan", 0, sale.Total + sale.Discounts, "Penjualan bruto"));
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.number,r.created_at,r.refund_amount
                FROM sale_returns r JOIN sales s ON s.id=r.sale_id
                WHERE s.status='Completed' AND r.created_at>=$from AND r.created_at<$to ORDER BY r.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var number = r.GetString(0); var date = r.GetString(1); var amount = r.GetInt64(2);
                rows.Add((date, number, "Retur Penjualan", amount, 0, "Retur penjualan"));
                rows.Add((date, number, "Kas", 0, amount, "Refund retur penjualan"));
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT e.created_at,e.category,e.method,e.amount,e.id
                FROM operating_expenses e LEFT JOIN expense_cancellations x ON x.expense_id=e.id
                WHERE x.id IS NULL AND e.created_at>=$from AND e.created_at<$to ORDER BY e.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var date = r.GetString(0); var category = r.GetString(1); var method = r.GetString(2);
                var amount = r.GetInt64(3); var id = r.GetInt64(4);
                rows.Add((date, "EXP-" + id, "Biaya - " + category, amount, 0, "Biaya operasional"));
                rows.Add((date, "EXP-" + id, method == "Tunai" ? "Kas" : "Bank Transfer", 0, amount, "Pembayaran biaya " + method));
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT number,invoice_date,total,supplier_reference FROM supplier_invoices
                WHERE invoice_date>=$from AND invoice_date<$to ORDER BY id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var number = r.GetString(0); var date = r.GetString(1); var total = r.GetInt64(2);
                rows.Add((date, number, "Pembelian/Persediaan", total, 0, "Faktur pemasok " + r.GetString(3)));
                rows.Add((date, number, "Utang Pemasok", 0, total, "Utang faktur pemasok"));
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT p.created_at,p.method,p.amount,p.invoice_id FROM supplier_payments p
                WHERE p.created_at>=$from AND p.created_at<$to ORDER BY p.id
                """;
            cmd.AddParam("$from", fromIso); cmd.AddParam("$to", toIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var date = r.GetString(0); var method = r.GetString(1); var amount = r.GetInt64(2); var invoiceId = r.GetInt64(3);
                var number = "PAY-" + invoiceId;
                rows.Add((date, number, "Utang Pemasok", amount, 0, "Pembayaran pemasok"));
                rows.Add((date, number, method == "Tunai" ? "Kas" : "Bank Transfer", 0, amount, "Pembayaran pemasok " + method));
            }
        }
        return rows;
    }

    public string ExportGeneralLedgerCsv(string folder, DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        var rows = BuildGeneralLedgerRows(from, to);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "jurnal_umum.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Tanggal,Nomor,Akun,Debit,Kredit,Keterangan");
        long totalDebit = 0, totalCredit = 0;
        foreach (var row in rows.OrderBy(r => r.Date).ThenBy(r => r.Number))
        {
            sb.AppendLine(string.Join(",", new[]
            {
                Escape(row.Date), Escape(row.Number), Escape(row.Account),
                Escape(row.Debit.ToString(CultureInfo.InvariantCulture)), Escape(row.Credit.ToString(CultureInfo.InvariantCulture)),
                Escape(row.Note)
            }));
            totalDebit += row.Debit; totalCredit += row.Credit;
        }
        if (totalDebit != totalCredit)
            throw new InvalidOperationException($"Jurnal umum tidak seimbang: debit {totalDebit:N0}, kredit {totalCredit:N0}.");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        new SettingsRepository().AddAudit("export.journal", $"Jurnal umum {from:yyyy-MM-dd} s/d {to:yyyy-MM-dd}: {rows.Count} baris, debit=kredit {totalDebit:N0}");
        return path;
    }

    /// <summary>Format jurnal import akuntansi (kolom KodeAkun) untuk software pembukuan lain.</summary>
    public string ExportCodedJournalCsv(string folder, DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        var rows = BuildGeneralLedgerRows(from, to);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "jurnal_import_akuntansi.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Tanggal,NoBukti,KodeAkun,NamaAkun,Debit,Kredit,Keterangan");
        foreach (var row in rows.OrderBy(r => r.Date).ThenBy(r => r.Number))
        {
            var (code, name) = AccountCode(row.Account);
            sb.AppendLine(string.Join(",", new[]
            {
                Escape(row.Date), Escape(row.Number), Escape(code), Escape(name),
                Escape(row.Debit.ToString(CultureInfo.InvariantCulture)), Escape(row.Credit.ToString(CultureInfo.InvariantCulture)),
                Escape(row.Note)
            }));
        }
        File.WriteAllText(target, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        new SettingsRepository().AddAudit("export.journal_coded", $"Jurnal format import akuntansi {from:yyyy-MM-dd} s/d {to:yyyy-MM-dd}: {rows.Count} baris");
        return target;
    }

    private static (string Code, string Name) AccountCode(string account) => account switch
    {
        "Kas" => ("1-1100", "Kas"),
        "Bank QRIS" => ("1-1210", "Bank QRIS"),
        "Bank Transfer" => ("1-1220", "Bank Transfer"),
        "Piutang Kasbon" => ("1-1300", "Piutang Kasbon"),
        "Gift Card" => ("2-1500", "Gift Card"),
        "Diskon Penjualan" => ("4-1100", "Diskon Penjualan"),
        "Harga Pokok Penjualan" => ("5-1000", "Harga Pokok Penjualan"),
        "Persediaan" => ("1-1400", "Persediaan"),
        "Penjualan" => ("4-1000", "Penjualan"),
        "Retur Penjualan" => ("4-1200", "Retur Penjualan"),
        "Pembelian/Persediaan" => ("1-1410", "Pembelian/Persediaan"),
        "Utang Pemasok" => ("2-1100", "Utang Pemasok"),
        _ when account.StartsWith("Biaya - ", StringComparison.Ordinal) => ("6-1000", account),
        _ => ("9-9999", account)
    };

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
    {
        value = SpreadsheetText.Safe(value);
        return value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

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
