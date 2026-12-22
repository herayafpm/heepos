using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

internal static class DocumentNumbers
{
    // Identifiers come only from this allowlist; document values are parameters.
    public static string Next(SqliteConnection conn, SqliteTransaction tx, string kind, DateTime date)
    {
        var table = kind switch { "INV" => "sales", "PO" => "purchase_orders", "SO" => "stock_opnames",
            "BILL" => "supplier_invoices", "PR" => "supplier_returns", "TRF" => "stock_transfers",
            _ => throw new ArgumentException("Jenis dokumen tidak valid.", nameof(kind)) };
        var prefix = $"{kind}-{date:yyyyMMdd}-";
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT ltrim(substr(number, length($prefix) + 1), '0') AS suffix FROM {table}
            WHERE number >= $prefix AND number < $end
              AND substr(number, length($prefix) + 1) <> ''
              AND substr(number, length($prefix) + 1) NOT GLOB '*[^0-9]*'
            ORDER BY length(suffix) DESC, suffix COLLATE BINARY DESC LIMIT 1
            """;
        cmd.AddParam("$prefix", prefix);
        cmd.AddParam("$end", prefix + "~");
        var suffix = cmd.ExecuteScalar() as string;
        long previous = 0;
        if (!string.IsNullOrEmpty(suffix) && (!long.TryParse(suffix, NumberStyles.None,
                CultureInfo.InvariantCulture, out previous) || previous == long.MaxValue))
            throw new InvalidOperationException("Nomor dokumen harian telah melampaui batas. Hubungi pengelola data.");
        return prefix + checked(previous + 1).ToString("D4", CultureInfo.InvariantCulture);
    }
}
