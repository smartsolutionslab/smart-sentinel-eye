using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

/// <summary>
/// The sweep runs against the real table (ADR-0103): the behaviour is one
/// SQL statement, and a fake that ignores it would prove nothing. Rows are
/// reserved through the real store and then backdated, so the sweep meets the
/// shape the hot path wrote.
/// </summary>
[Collection(AspireCollection.Name)]
public class VariableValueRequestDedupSweepIntegrationTests(AspireFixture aspire)
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    [Fact]
    public async Task A_dedup_row_older_than_seven_days_is_deleted_by_the_sweep()
    {
        var name = NewName();
        var causing = Guid.CreateVersion7();
        await ReserveAsync(name, causing);
        await BackdateAsync(name, causing, TimeSpan.FromDays(7) + TimeSpan.FromHours(1));
        var sweep = await CreateSweepAsync();

        await sweep.RunOnceAsync(CancellationToken.None);

        (await CountAsync(name, causing)).ShouldBe(0);
    }

    [Fact]
    public async Task Every_expired_row_is_deleted_in_one_run_even_past_one_batch()
    {
        var name = NewName();
        await SeedExpiredAsync(name, VariableValueRequestDedupSweepHostedService.BatchSize + 1, TimeSpan.FromDays(8));
        var sweep = await CreateSweepAsync();

        await sweep.RunOnceAsync(CancellationToken.None);

        (await CountByNameAsync(name)).ShouldBe(0);
    }

    [Fact]
    public async Task A_dedup_row_younger_than_seven_days_survives_the_sweep_and_still_refuses_a_redelivery()
    {
        var name = NewName();
        var causing = Guid.CreateVersion7();
        await ReserveAsync(name, causing);
        await BackdateAsync(name, causing, TimeSpan.FromDays(7) - TimeSpan.FromHours(1));
        var sweep = await CreateSweepAsync();

        await sweep.RunOnceAsync(CancellationToken.None);

        (await CountAsync(name, causing)).ShouldBe(1);
        (await ReserveAsync(name, causing)).ShouldBeFalse();
    }

    private static string NewName() => $"sweep-{Guid.CreateVersion7():N}";

    private async Task<bool> ReserveAsync(string name, Guid causing)
    {
        await using var db = await aspire.CreateSystemVariablesDbContextAsync();
        VariableValueRequestDedupStore store = new(db);

        return await store.TryReserveAsync(Munich, name, causing, CancellationToken.None);
    }

    private async Task BackdateAsync(string name, Guid causing, TimeSpan age)
    {
        await using var db = await aspire.CreateSystemVariablesDbContextAsync();

        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE variable_value_request_dedup
               SET seen_at = NOW() - {3}
             WHERE fab = {0} AND variable_name = {1} AND causing_event_identifier = {2};
            """,
            Munich.Value,
            name,
            causing,
            age);
    }

    private async Task SeedExpiredAsync(string name, int count, TimeSpan age)
    {
        await using var db = await aspire.CreateSystemVariablesDbContextAsync();

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO variable_value_request_dedup (fab, variable_name, causing_event_identifier, seen_at)
            SELECT {0}, {1}, gen_random_uuid(), NOW() - {3}
              FROM generate_series(1, {2});
            """,
            Munich.Value,
            name,
            count,
            age);
    }

    private async Task<int> CountAsync(string name, Guid causing)
    {
        await using var db = await aspire.CreateSystemVariablesDbContextAsync();

        var rows = await db.Database
            .SqlQueryRaw<int>(
                """
                SELECT COUNT(*)::int AS "Value"
                  FROM variable_value_request_dedup
                 WHERE fab = {0} AND variable_name = {1} AND causing_event_identifier = {2};
                """,
                Munich.Value,
                name,
                causing)
            .ToArrayAsync();

        return rows.Single();
    }

    private async Task<int> CountByNameAsync(string name)
    {
        await using var db = await aspire.CreateSystemVariablesDbContextAsync();

        var rows = await db.Database
            .SqlQueryRaw<int>(
                """SELECT COUNT(*)::int AS "Value" FROM variable_value_request_dedup WHERE variable_name = {0};""",
                name)
            .ToArrayAsync();

        return rows.Single();
    }

    private async Task<VariableValueRequestDedupSweepHostedService> CreateSweepAsync()
    {
        var connectionString =
            await aspire.App.GetConnectionStringAsync(AspireFixture.SystemVariablesConnectionName);

        ServiceCollection services = new();
        services.AddDbContext<SystemVariablesDbContext>(options => options.UseNpgsql(connectionString));
        var provider = services.BuildServiceProvider();

        return new VariableValueRequestDedupSweepHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<VariableValueRequestDedupSweepHostedService>.Instance);
    }
}
