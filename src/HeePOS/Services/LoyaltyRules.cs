using HeePOS.Data;
using Microsoft.Data.Sqlite;

namespace HeePOS.Services;

public sealed record LoyaltyRules(long EarnEvery = 10000, long RedeemValue = 100)
{
    public long Earn(long total) => Math.Max(0, total) / EarnEvery;
    public long Discount(long points) => checked(points * RedeemValue);
    public static LoyaltyRules Read(SettingsRepository settings) => From(settings.GetSnapshot(refresh: true));
    public static LoyaltyRules From(IReadOnlyDictionary<string, string> values)
    {
        long Value(string key, long fallback) => !values.TryGetValue(key, out var text) ? fallback
            : long.TryParse(text, out var number) && number is >= 1 and <= 1000000000 ? number
            : throw new InvalidOperationException("Aturan poin tidak valid: " + key);
        return new(Value("member.earn_every", 10000), Value("member.redeem_value", 100));
    }
    internal static LoyaltyRules Read(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT key,value FROM settings WHERE key IN ('member.earn_every','member.redeem_value')";
        using var reader = cmd.ExecuteReader(); var values = new Dictionary<string,string>();
        while (reader.Read()) values[reader.GetString(0)] = reader.GetString(1);
        return From(values);
    }
    public static void Save(SettingsRepository settings, long earnEvery, long redeemValue)
    {
        var values = new Dictionary<string,string> { ["member.earn_every"] = earnEvery.ToString(), ["member.redeem_value"] = redeemValue.ToString() };
        _ = From(values);
        settings.SetMany([("member.earn_every", earnEvery), ("member.redeem_value", redeemValue)], "Aturan perolehan dan nilai tukar poin", "member.rules");
    }
}
