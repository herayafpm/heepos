using System.Runtime.CompilerServices;

namespace HeePOS.Infrastructure;

/// <summary>
/// Microsoft.Data.Sqlite.Core does not select a provider automatically. The
/// module initializer runs before any connection is opened and installs the
/// SQLCipher-backed provider (which also opens ordinary SQLite files).
/// </summary>
internal static class SqliteProvider
{
    [ModuleInitializer]
    internal static void Initialize() => SQLitePCL.Batteries_V2.Init();
}
