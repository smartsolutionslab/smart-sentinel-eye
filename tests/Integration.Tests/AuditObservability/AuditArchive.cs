using SmartSentinelEye.Integration.Tests.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>The audit archive of the shared stack.</summary>
internal static class AuditArchive
{
    public const string Bucket = "audit-archive";

    /// <summary>
    /// No service waits for the store. One that asks too early may wait minutes for an answer, because
    /// something in front of the store accepts connections before it is up.
    /// </summary>
    public static Task WaitUntilUpAsync(AspireFixture aspire) =>
        aspire.App.ResourceNotifications.WaitForResourceHealthyAsync("object-store", TestContext.Current.CancellationToken);

    public static async Task<ArchiveStore> OpenAsync(AspireFixture aspire)
    {
        await WaitUntilUpAsync(aspire);
        return ArchiveStore.From(await aspire.App.GetConnectionStringAsync("audit-archive"));
    }
}
