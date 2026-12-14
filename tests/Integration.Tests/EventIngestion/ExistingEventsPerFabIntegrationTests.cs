using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public class ExistingEventsPerFabIntegrationTests(AspireFixture aspire)
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly FabIdentifier Dresden = FabIdentifier.From("dresden");

    [Fact]
    public async Task An_identifier_stored_only_for_another_fab_in_the_batch_is_not_reported()
    {
        var stored = EventIdentifier.New();
        await SeedAsync((Munich, stored));

        var existing = await CountExistingAsync((Munich, EventIdentifier.New()), (Dresden, stored));

        existing.ShouldBe(0);
    }

    [Fact]
    public async Task The_same_identifier_stored_for_two_fabs_is_reported_once_for_each()
    {
        var identifier = EventIdentifier.New();
        await SeedAsync((Munich, identifier), (Dresden, identifier));

        var existing = await CountExistingAsync((Munich, identifier), (Dresden, identifier));

        existing.ShouldBe(2);
    }

    [Fact]
    public async Task A_stored_pair_is_reported_and_an_unstored_one_is_not()
    {
        var identifier = EventIdentifier.New();
        await SeedAsync((Munich, identifier));

        var existing = await CountExistingAsync((Munich, identifier), (Munich, EventIdentifier.New()));

        existing.ShouldBe(1);
    }

    private async Task SeedAsync(params (FabIdentifier Fab, EventIdentifier Identifier)[] pairs)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        SystemClock clock = new();
        foreach (var (fab, identifier) in pairs)
        {
            database.Events.Add(EventAggregate.Ingest(
                identifier,
                fab,
                Source.Plc,
                DeviceIdentifier.From("existing-pairs-probe"),
                Kind.From("PlcCycleStart"),
                OccurredAt.From(DateTimeOffset.UtcNow),
                Payload.From("{\"probe\":\"existing-pairs\"}"),
                clock));
        }

        await database.SaveChangesAsync();
    }

    // Counted here so the file compiles whatever element type ExistingAsync returns.
    private async Task<int> CountExistingAsync(
        params (FabIdentifier Fab, EventIdentifier Identifier)[] candidates)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        EventRepository repository = new(database, new NotUsed(), new NotUsed());

        var existing = await repository.ExistingAsync(candidates, CancellationToken.None);
        return existing.Count;
    }

    private sealed class NotUsed : ITransactionalCommit, IDomainEventDispatcher
    {
        public Task CommitAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
