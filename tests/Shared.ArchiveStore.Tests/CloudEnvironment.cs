using System.Runtime.CompilerServices;

namespace SmartSentinelEye.Shared.ArchiveStore.Tests;

/// <summary>
/// Runs all tests as on a machine that is set up for a cloud. The SDK reads these settings once per process, so a
/// single test cannot set them.
/// </summary>
internal static class CloudEnvironment
{
    [ModuleInitializer]
    public static void Set()
    {
        Environment.SetEnvironmentVariable("AWS_USE_FIPS_ENDPOINT", "true");
        Environment.SetEnvironmentVariable("AWS_USE_DUALSTACK_ENDPOINT", "true");
    }
}
