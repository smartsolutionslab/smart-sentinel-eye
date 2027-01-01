using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>The service of the shared stack takes the same lock every few seconds, so taking it is repeated.</summary>
[Collection(AspireCollection.Name)]
public sealed class AuditRetentionLockIntegrationTests(AspireFixture aspire)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Only_one_process_holds_the_retention_lock_at_a_time()
    {
        await using var held = await TakeAsync();

        (await Lock().TryTakeAsync(CancellationToken.None)).HasValue.ShouldBeFalse();
    }

    [Fact]
    public async Task The_lock_is_free_again_once_it_is_given_back()
    {
        await (await TakeAsync()).DisposeAsync();

        await (await TakeAsync()).DisposeAsync();
    }

    [Fact]
    public async Task Giving_back_a_lock_whose_session_is_gone_does_not_hide_how_the_run_ended()
    {
        var held = await TakeAsync();
        await using var context = await new Contexts(aspire).CreateDbContextAsync();
        (await context.Database
            .SqlQuery<int>($"""
                SELECT count(pg_terminate_backend(pid, 10000))::int AS "Value" FROM pg_locks
                WHERE locktype = 'advisory' AND granted
                  AND ((classid::bigint << 32) | objid::bigint) = hashtextextended('audit-observability retention', 0)
                """)
            .SingleAsync()).ShouldBe(1);

        await Should.NotThrowAsync(async () => await held.DisposeAsync());

        await (await TakeAsync()).DisposeAsync();
    }

    private PostgresAuditRetentionLock Lock() => new(new Contexts(aspire), NullLogger<PostgresAuditRetentionLock>.Instance);

    private async Task<IAsyncDisposable> TakeAsync()
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Patience)
        {
            var taken = await Lock().TryTakeAsync(CancellationToken.None);
            if (taken.HasValue)
            {
                return taken.Value;
            }

            await Task.Delay(100);
        }

        throw new Xunit.Sdk.XunitException($"the retention lock did not become free within {Patience.TotalSeconds}s");
    }

    private sealed class Contexts(AspireFixture aspire) : IDbContextFactory<AuditObservabilityDbContext>
    {
        public AuditObservabilityDbContext CreateDbContext() => throw new NotSupportedException();

        public Task<AuditObservabilityDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            aspire.CreateAuditObservabilityDbContextAsync(cancellationToken);
    }
}
