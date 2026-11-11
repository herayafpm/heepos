using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HeePOS.Tests;

internal static class TestBootstrap
{
    internal static readonly string DataDirectory =
        Path.Combine(Path.GetTempPath(), "heepos-xunit-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "The data directory must be selected before AppPaths initializes.")]
    internal static void Initialize()
    {
        Directory.CreateDirectory(DataDirectory);
        Environment.SetEnvironmentVariable("HEEPOS_DATA", DataDirectory);
        Environment.SetEnvironmentVariable("HEEPOS_SQLITE_SYNCHRONOUS", "NORMAL");
    }
}
