using System.IO;
using HeePOS.Data;
using Xunit;

namespace HeePOS.Tests;

public sealed class DatabaseFixture
{
    public DatabaseFixture()
    {
        Db.Initialize();
        var settings = new SettingsRepository();
        settings.SetMany([
            ("backup.folder", Path.Combine(TestBootstrap.DataDirectory, "backup")),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", true),
            ("backup.last_date", "")
        ]);
    }
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "database";
}
