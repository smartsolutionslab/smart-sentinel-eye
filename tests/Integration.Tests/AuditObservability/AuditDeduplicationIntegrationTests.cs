using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>What counts as the same event for the audit, asked of the real hypertable (ADR-0126).</summary>
[Collection(AspireCollection.Name)]
public class AuditDeduplicationIntegrationTests(AspireFixture aspire)
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly EventIdentifier shared = EventIdentifier.From(Guid.CreateVersion7());

    [Fact]
    public async Task Two_fabs_that_send_the_same_identifier_at_the_same_moment_are_both_audited()
    {
        await DeliverAsync("munich");
        await DeliverAsync("dresden");

        (await StoredAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task A_redelivered_event_is_audited_once()
    {
        await DeliverAsync("munich");
        await DeliverAsync("munich");

        (await StoredAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_redelivered_event_without_a_fab_is_audited_once()
    {
        await DeliverAsync(null);
        await DeliverAsync(null);

        (await StoredAsync()).ShouldBe(1);
    }

    private async Task DeliverAsync(string? fab)
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        AuditEventRepository repository = new(context);
        V1Envelope envelope = new(
            EventTypeName: "FabEventIngestedV1",
            OccurredAt: OccurredAt,
            Fab: fab is null ? Option<FabIdentifier>.None : Option<FabIdentifier>.Some(FabIdentifier.From(fab)),
            Actor: ActorIdentifier.System,
            ActorUsername: Option<string>.None,
            EventIdentifier: shared,
            Payload: "{}");

        repository.Add(AuditEventEntity.From(envelope, V1Mapping.Unmapped, new SystemClock()));
        await repository.SaveAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> StoredAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        return await context.AuditEvents.CountAsync(
            audit => audit.EventIdentifier == shared, TestContext.Current.CancellationToken);
    }
}
