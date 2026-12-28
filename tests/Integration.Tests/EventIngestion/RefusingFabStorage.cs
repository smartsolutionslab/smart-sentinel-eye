using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Makes every write for one fab fail while the database stays healthy. Not by taking the
/// partition away: missing storage is not retried, and an outage is.
/// </summary>
internal static class RefusingFabStorage
{
    public static async Task StartAsync(AspireFixture aspire, string fab)
    {
        await DefineAsync(aspire, "RAISE EXCEPTION ''refused by the test''");
        await ExecuteAsync(aspire, $"""
            CREATE OR REPLACE TRIGGER refuse_event BEFORE INSERT ON events_{fab}
                FOR EACH ROW EXECUTE FUNCTION refuse_event();
            """);
    }

    // The trigger stays: dropping it locks the table, and that deadlocks with the events being retried.
    public static Task StopAsync(AspireFixture aspire) => DefineAsync(aspire, "RETURN NEW");

    private static Task DefineAsync(AspireFixture aspire, string body) =>
        ExecuteAsync(aspire, $"""
            CREATE OR REPLACE FUNCTION refuse_event() RETURNS trigger LANGUAGE plpgsql AS
            'BEGIN {body}; END';
            """);

    private static async Task ExecuteAsync(AspireFixture aspire, string sql)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        await database.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
    }
}
