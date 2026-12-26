using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Domain.Wall;
using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

[Collection(AspireCollection.Name)]
public sealed class WallSwitchRequestReceiptSweepIntegrationTests(AspireFixture aspire)
{
    private static readonly TimeSpan Retention = WallSwitchRequestReceiptSweepHostedService.Retention;

    private readonly RuleIdentifier rule = RuleIdentifier.From(Guid.CreateVersion7());
    private readonly CausingEventIdentifier causing = CausingEventIdentifier.From(Guid.CreateVersion7());

    [Fact]
    public async Task A_receipt_older_than_its_retention_is_deleted()
    {
        await ReserveAsync();
        await BackdateAsync(Retention + TimeSpan.FromHours(1));

        await SweepAsync();

        (await ReserveAsync()).ShouldBeTrue("the receipt is gone, so the pair can be reserved again");
    }

    [Fact]
    public async Task A_receipt_within_its_retention_still_refuses_a_redelivery()
    {
        await ReserveAsync();
        await BackdateAsync(Retention - TimeSpan.FromHours(1));

        await SweepAsync();

        (await ReserveAsync()).ShouldBeFalse();
    }

    private async Task<bool> ReserveAsync()
    {
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();
        WallSwitchRequestDedupStore store = new(context);

        return await store.TryReserveAsync(rule, causing, WallIdentifier.New(), CancellationToken.None);
    }

    private async Task BackdateAsync(TimeSpan age)
    {
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();

        await context.Database.ExecuteSqlRawAsync(
            """
            UPDATE wall_switch_request_receipts
               SET received_at = NOW() - {2}
             WHERE rule_id = {0} AND causing_event_id = {1};
            """,
            rule.Value,
            causing.Value,
            age);
    }

    private async Task SweepAsync()
    {
        var connectionString =
            await aspire.App.GetConnectionStringAsync(AspireFixture.LayoutCompositionConnectionName);
        ServiceCollection services = new();
        services.AddDbContext<LayoutCompositionDbContext>(options => options.UseNpgsql(connectionString));
        using var provider = services.BuildServiceProvider();
        using WallSwitchRequestReceiptSweepHostedService sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<WallSwitchRequestReceiptSweepHostedService>.Instance);

        await sweep.RunOnceAsync(CancellationToken.None);
    }
}
