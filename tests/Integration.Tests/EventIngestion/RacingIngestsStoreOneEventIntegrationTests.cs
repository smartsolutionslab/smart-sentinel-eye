using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.EventHandlers;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.Event.Events;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public class RacingIngestsStoreOneEventIntegrationTests(AspireFixture aspire)
{
    private static readonly FabIdentifier Dresden = FabIdentifier.From("dresden");

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly ConcurrentBag<FabEventIngestedV1> released = [];

    [Fact]
    public async Task A_writer_that_checked_before_another_committed_cannot_store_a_second_copy()
    {
        var identifier = EventIdentifier.New();
        var envelope = Envelope(identifier);
        await using var winner = await UnitAsync();
        await using var loser = await UnitAsync();
        var loserHandler = loser.SingleHandler(
            repository => new InterleavingRepository(repository)
            {
                AfterExists = () => winner.SingleHandler().HandleAsync(
                    new IngestEventCommand(envelope), CancellationToken.None),
            });

        var outcome = await OutcomeAsync(
            () => loserHandler.HandleAsync(new IngestEventCommand(envelope), CancellationToken.None));

        (await RowsAsync(identifier)).ShouldBe(1, "a second copy of the event was stored");
        ReleasedFor(identifier).ShouldBe(1, "a second announcement would reach the bus");
        AssertRefusedByUniqueViolation(outcome);
    }

    [Fact]
    public async Task A_writer_waiting_on_an_uncommitted_copy_is_refused_when_that_copy_commits()
    {
        var identifier = EventIdentifier.New();
        await using var first = await UnitAsync();
        await using var second = await UnitAsync();
        await using var transaction = await first.Database.Database.BeginTransactionAsync();
        first.Repository.Add(Ingested(identifier));
        await first.Database.SaveChangesAsync();

        var waiting = OutcomeAsync(async () =>
        {
            second.Repository.Add(Ingested(identifier));
            await second.Repository.SaveAsync(CancellationToken.None);
        });
        await Task.Delay(TimeSpan.FromSeconds(1));
        await transaction.CommitAsync();
        var outcome = await waiting.WaitAsync(Bound);

        (await RowsAsync(identifier)).ShouldBe(1, "a second copy of the event was stored");
        AssertRefusedByUniqueViolation(outcome);
    }

    [Fact]
    public async Task A_batch_that_races_a_single_ingest_of_one_of_its_events_commits_none_of_its_rows()
    {
        var first = EventIdentifier.New();
        var raced = EventIdentifier.New();
        var third = EventIdentifier.New();
        EventEnvelope[] envelopes = [Envelope(first), Envelope(raced), Envelope(third)];
        await using var winner = await UnitAsync();
        await using var batch = await UnitAsync();
        var batchHandler = batch.BatchHandler(
            repository => new InterleavingRepository(repository)
            {
                AfterExisting = () => winner.SingleHandler().HandleAsync(
                    new IngestEventCommand(envelopes[1]), CancellationToken.None),
            });

        var outcome = await OutcomeAsync(
            () => batchHandler.HandleAsync(new IngestEventBatchCommand(envelopes), CancellationToken.None));

        (await RowsAsync(raced)).ShouldBe(1, "the raced event was stored twice");
        (await RowsAsync(first)).ShouldBe(0, "the batch's other rows committed around the refused one");
        (await RowsAsync(third)).ShouldBe(0, "the batch's other rows committed around the refused one");
        released.Select(announced => announced.EventIdentifier)
            .ShouldBe([raced.Value], "only the winner's announcement may be released");
        AssertRefusedByUniqueViolation(outcome);
    }

    [Fact]
    public async Task A_write_that_fails_before_its_commit_leaves_nothing_that_refuses_its_retry()
    {
        var identifier = EventIdentifier.New();
        var envelope = Envelope(identifier);
        await using var failing = await UnitAsync(failCommit: true);
        await using var retry = await UnitAsync();

        var outcome = await OutcomeAsync(
            () => failing.SingleHandler().HandleAsync(new IngestEventCommand(envelope), CancellationToken.None));
        outcome.ShouldNotBeNull("the first write was meant to fail");
        await retry.SingleHandler().HandleAsync(new IngestEventCommand(envelope), CancellationToken.None);

        (await RowsAsync(identifier)).ShouldBe(1, "the failed write left something behind that refused its retry");
        ReleasedFor(identifier).ShouldBe(1);
    }

    private static void AssertRefusedByUniqueViolation(Exception? outcome)
    {
        outcome.ShouldBeAssignableTo<DbUpdateException>("the second writer was not refused");
        var inner = outcome?.InnerException as PostgresException;
        inner.ShouldNotBeNull("the refusal did not come from Postgres");
        inner.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    private static EventEnvelope Envelope(EventIdentifier identifier) =>
        new(
            identifier,
            Dresden,
            Source.Plc,
            DeviceIdentifier.From("racing-ingests"),
            Kind.From("PlcCycleStart"),
            OccurredAt.From(DateTimeOffset.UtcNow),
            Payload.From("{\"probe\":\"racing-ingests\"}"));

    private static EventAggregate Ingested(EventIdentifier identifier)
    {
        var envelope = Envelope(identifier);
        return EventAggregate.Ingest(
            identifier,
            envelope.Fab,
            envelope.Source,
            envelope.Device,
            envelope.Kind,
            envelope.OccurredAt,
            envelope.Payload,
            new SystemClock());
    }

    private static async Task<Exception?> OutcomeAsync(Func<Task> work)
    {
        try
        {
            await work();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private int ReleasedFor(EventIdentifier identifier) =>
        released.Count(announced => announced.EventIdentifier == identifier.Value);

    private async Task<long> RowsAsync(EventIdentifier identifier)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<long>(
                "SELECT count(*) AS \"Value\" FROM events WHERE fab_id = 'dresden' AND event_id = {0}",
                identifier.Value)
            .SingleAsync();
    }

    private async Task<Unit> UnitAsync(bool failCommit = false) =>
        new(await aspire.CreateEventIngestionDbContextAsync(), released, failCommit);

    /// <summary>
    /// One writer: its own database context, the real repository and the real
    /// domain-event handler. Its commit releases the captured announcements
    /// only after the save has returned, which is what <see cref="ITransactionalCommit"/>
    /// promises of the real outbox.
    /// </summary>
    private sealed class Unit : ITransactionalCommit, IDomainEventDispatcher, IEventBus, IAsyncDisposable
    {
        private readonly ConcurrentBag<FabEventIngestedV1> sharedReleased;
        private readonly List<FabEventIngestedV1> captured = [];
        private readonly bool failCommit;
        private readonly EventIngestedDomainEventHandler domainEventHandler;

        public Unit(EventIngestionDbContext database, ConcurrentBag<FabEventIngestedV1> released, bool failCommit)
        {
            Database = database;
            sharedReleased = released;
            this.failCommit = failCommit;
            domainEventHandler = new EventIngestedDomainEventHandler(
                this, new NoJourney(), NullLogger<EventIngestedDomainEventHandler>.Instance);
            Repository = new EventRepository(database, this, this);
        }

        public EventIngestionDbContext Database { get; }

        public EventRepository Repository { get; }

        public IngestEventCommandHandler SingleHandler(Func<IEventRepository, IEventRepository>? decorate = null) =>
            new(
                decorate is null ? Repository : decorate(Repository),
                new ThrowingDeadLetters(),
                new SystemClock(),
                new EventTypeAdmission(new AdmitAll()),
                NullLogger<IngestEventCommandHandler>.Instance);

        public IngestEventBatchCommandHandler BatchHandler(Func<IEventRepository, IEventRepository>? decorate = null) =>
            new(
                decorate is null ? Repository : decorate(Repository),
                new ThrowingDeadLetters(),
                new SystemClock(),
                new EventTypeAdmission(new AdmitAll()),
                NullLogger<IngestEventBatchCommandHandler>.Instance);

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            if (failCommit)
            {
                throw new InvalidOperationException("the commit was made to fail");
            }

            await Database.SaveChangesAsync(cancellationToken);
            foreach (var announcement in captured)
            {
                sharedReleased.Add(announcement);
            }

            captured.Clear();
        }

        public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken)
        {
            foreach (var domainEvent in domainEvents.OfType<EventIngestedDomainEvent>())
            {
                await domainEventHandler.Handle(domainEvent, cancellationToken);
            }
        }

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            if (integrationEvent is FabEventIngestedV1 announcement)
            {
                captured.Add(announcement);
            }

            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    /// <summary>
    /// Runs another writer's whole unit of work between this writer's
    /// existence check and its save, then answers the check as it stood before.
    /// </summary>
    private sealed class InterleavingRepository(IEventRepository inner) : IEventRepository
    {
        public Func<Task>? AfterExists { get; init; }

        public Func<Task>? AfterExisting { get; init; }

        public Task<Option<EventAggregate>> GetByIdentifierAsync(
            FabIdentifier fab, EventIdentifier identifier, CancellationToken cancellationToken) =>
            inner.GetByIdentifierAsync(fab, identifier, cancellationToken);

        public async Task<bool> ExistsAsync(
            FabIdentifier fab, EventIdentifier identifier, CancellationToken cancellationToken)
        {
            var answer = await inner.ExistsAsync(fab, identifier, cancellationToken);
            if (AfterExists is not null)
            {
                await AfterExists();
            }

            return answer;
        }

        public async Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
            IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
            CancellationToken cancellationToken)
        {
            var answer = await inner.ExistingAsync(candidates, cancellationToken);
            if (AfterExisting is not null)
            {
                await AfterExisting();
            }

            return answer;
        }

        public void Add(EventAggregate @event) => inner.Add(@event);

        public Task SaveAsync(CancellationToken cancellationToken) => inner.SaveAsync(cancellationToken);
    }

    private sealed class AdmitAll : IEventTypeAdmissionSource
    {
        public Task<IReadOnlyDictionary<(FabIdentifier Fab, Source Source), EventTypeMode>> DeclaredSourceModesAsync(
            IReadOnlyCollection<FabIdentifier> fabs, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<(FabIdentifier Fab, Source Source), EventTypeMode>>(
                new Dictionary<(FabIdentifier, Source), EventTypeMode>());

        public Task<IReadOnlySet<Kind>> RegisteredKindsAsync(
            FabIdentifier fab, IReadOnlyCollection<Kind> kinds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Kind>>(new HashSet<Kind>());
    }

    private sealed class ThrowingDeadLetters : IDeadLetterRepository
    {
        public void Add(DeadLetter deadLetter) => throw new InvalidOperationException("no dead letter expected");

        public Task SaveAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no dead letter expected");

        public Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no dead letter expected");
    }

    private sealed class NoJourney : IJourneyOrigin, IJourney
    {
        public IJourney Begin(string name) => this;

        public void Failed(Exception exception)
        {
        }

        public void Dispose()
        {
        }
    }
}
