using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class ProductRepository
{
    public List<string> GetCategories()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM categories ORDER BY name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<string>();
        while (reader.Read()) list.Add(reader.GetString(0));
        return list;
    }

    public List<CategoryInfo> GetCategoryUsage()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.name, COUNT(p.id)
            FROM categories c
            LEFT JOIN products p ON TRIM(p.category) = c.name
            GROUP BY c.name
            ORDER BY c.name COLLATE NOCASE
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<CategoryInfo>();
        while (reader.Read())
        {
            list.Add(new CategoryInfo
            {
                Name = reader.GetString(0),
                ProductCount = reader.GetInt32(1)
            });
        }
        return list;
    }

    public void EnsureCategory(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name)) CreateCategory(name.Trim(), rejectDuplicate: false);
    }

    public void AddCategory(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Nama kategori wajib diisi.");
        CreateCategory(name.Trim(), rejectDuplicate: true);
    }

    private static void CreateCategory(string name, bool rejectDuplicate)
    {
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT id FROM categories WHERE name=$name COLLATE NOCASE";
            check.AddParam("$name", name);
            if (check.ExecuteScalar() is not null)
            {
                if (rejectDuplicate) throw new InvalidOperationException("Kategori sudah ada.");
                return;
            }
        }
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO categories(name) VALUES($name)"; cmd.AddParam("$name", name); cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "category.add", name); tx.Commit();
    }

    private static (long Id, string Name) FindCategory(SqliteConnection conn, SqliteTransaction tx, string name)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,name FROM categories WHERE name=$name COLLATE NOCASE ORDER BY CASE WHEN name=$name THEN 0 ELSE 1 END,id LIMIT 1";
        cmd.AddParam("$name", name); using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("Kategori tidak ditemukan. Muat ulang daftar kategori.");
        return (reader.GetInt64(0), reader.GetString(1));
    }

    public void RenameCategory(string oldName, string newName)
    {
        oldName = (oldName ?? "").Trim(); newName = (newName ?? "").Trim();
        if (oldName.Length == 0 || newName.Length == 0) throw new InvalidOperationException("Nama kategori lama dan baru wajib diisi.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        var category = FindCategory(conn, tx, oldName);
        if (category.Name == newName) return;
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT id FROM categories WHERE name=$name COLLATE NOCASE AND id<>$id";
            check.AddParam("$name", newName); check.AddParam("$id", category.Id);
            if (check.ExecuteScalar() is not null) throw new InvalidOperationException("Nama kategori sudah dipakai.");
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "UPDATE categories SET name=$new WHERE id=$id";
            cmd.AddParam("$new", newName); cmd.AddParam("$id", category.Id); cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "UPDATE products SET category=$new WHERE category=$old";
            cmd.AddParam("$new", newName); cmd.AddParam("$old", category.Name); cmd.ExecuteNonQuery();
        }
        AuditLog.Write(conn, tx, "category.rename", $"#{category.Id}: {category.Name} -> {newName}"); tx.Commit();
    }

    public void DeleteCategory(string name)
    {
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        var category = FindCategory(conn, tx, (name ?? "").Trim());
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT COUNT(*) FROM products WHERE category=$name COLLATE NOCASE";
            check.AddParam("$name", category.Name);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                throw new InvalidOperationException("Kategori masih dipakai produk. Pindahkan produknya terlebih dahulu.");
        }
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM categories WHERE id=$id"; cmd.AddParam("$id", category.Id); cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "category.delete", $"#{category.Id}: {category.Name}"); tx.Commit();
    }
}
