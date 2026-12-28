using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public sealed class DeadLetterSweepIntegrationTests(AspireFixture aspire)
{
    private static readonly TimeSpan Expired = DeadLetterSweepHostedService.Retention + TimeSpan.FromHours(1);
    private static readonly TimeSpan Fresh = DeadLetterSweepHostedService.Retention - TimeSpan.FromHours(1);

    [Theory]
    [InlineData("Refused")]
    [InlineData("ParseFailure")]
    public async Task A_refused_event_is_deleted_after_its_retention(string reason)
    {
        var expired = await SeedAsync(reason, "Held", Expired);
        var fresh = await SeedAsync(reason, "Held", Fresh);

        await SweepAsync();

        (await ExistsAsync(expired)).ShouldBeFalse();
        (await ExistsAsync(fresh)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Held")]
    [InlineData("Promoted")]
    public async Task An_event_of_an_unknown_type_is_never_deleted(string state)
    {
        var held = await SeedAsync("UnknownEventType", state, Expired);

        await SweepAsync();

        (await ExistsAsync(held)).ShouldBeTrue("the row is the only copy of the event");
    }

    private async Task<Guid> SeedAsync(string reason, string state, TimeSpan age)
    {
        var identifier = Guid.CreateVersion7();
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO dead_letters (dead_letter_id, topic, fab, raw_payload, error, reason, kind, state, rejected_at, version)
            VALUES ({0}, 'fab/hamburg/plc/dev-1', 'hamburg', '{{}}', 'seeded', {1}, 'SweepProbe', {2}, NOW() - {3}, 0);
            """,
            identifier,
            reason,
            state,
            age);
        return identifier;
    }

    private async Task<bool> ExistsAsync(Guid identifier)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        return await context.Database
            .SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM dead_letters WHERE dead_letter_id = {0}", identifier)
            .SingleAsync() == 1;
    }

    private async Task SweepAsync()
    {
        var connectionString =
            await aspire.App.GetConnectionStringAsync(AspireFixture.EventIngestionConnectionName);
        ServiceCollection services = new();
        services.AddDbContext<EventIngestionDbContext>(options => options.UseNpgsql(connectionString));
        using var provider = services.BuildServiceProvider();
        using DeadLetterSweepHostedService sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<DeadLetterSweepHostedService>.Instance);

        await sweep.RunOnceAsync(CancellationToken.None);
    }
}
