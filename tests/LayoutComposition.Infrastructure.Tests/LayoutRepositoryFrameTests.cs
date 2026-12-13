using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.LayoutComposition.Application;
using SmartSentinelEye.LayoutComposition.Application.EventHandlers;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Layout.Events;
using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

/// <summary>
/// The domain-event handlers run before the commit, so whatever they send has
/// already left when the commit fails. These cases drive the real repository,
/// dispatcher and handlers against a scripted commit.
/// </summary>
public class LayoutRepositoryFrameTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_save_whose_commit_fails_sends_no_frame()
    {
        RecordingBus bus = new();
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => throw new DbUpdateConcurrencyException());
        var repository = RepositoryWithAPublishedSupersession(bus, broadcaster, commit);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(
            () => repository.SaveAsync(CancellationToken.None));

        broadcaster.Frames.ShouldBeEmpty("a frame for a write that never landed tells a kiosk about a revision that does not exist");
    }

    [Fact]
    public async Task Both_announcements_are_captured_before_the_commit()
    {
        RecordingBus bus = new();
        RecordingBroadcaster broadcaster = new();
        List<string> seenByCommit = [];
        ScriptedCommit commit = new(() => seenByCommit.AddRange(bus.Published));
        var repository = RepositoryWithAPublishedSupersession(bus, broadcaster, commit);

        await repository.SaveAsync(CancellationToken.None);

        seenByCommit.ShouldBe([nameof(LayoutRevisionArchivedV1), nameof(LayoutRevisionPublishedV2)]);
    }

    private static LayoutRepository RepositoryWithAPublishedSupersession(
        RecordingBus bus,
        RecordingBroadcaster broadcaster,
        ScriptedCommit commit)
    {
        var services = new ServiceCollection()
            .AddSingleton<IEventBus>(bus)
            .AddSingleton<ILayoutLifecycleBroadcaster>(broadcaster)
            .AddScoped<IDomainEventHandler<LayoutRevisionPublishedDomainEvent>, LayoutRevisionPublishedDomainEventHandler>()
            .AddScoped<IDomainEventHandler<LayoutRevisionArchivedDomainEvent>, LayoutRevisionArchivedDomainEventHandler>()
            .BuildServiceProvider();

        var dbContext = new LayoutCompositionDbContext(
            new DbContextOptionsBuilder<LayoutCompositionDbContext>()
                .UseNpgsql("Host=not-connected;Database=none;Username=none;Password=none")
                .Options);
        dbContext.Layouts.Add(APublishedLayoutWithASupersedingRevision());

        return new LayoutRepository(dbContext, commit, new DomainEventDispatcher(services));
    }

    private static Layout APublishedLayoutWithASupersedingRevision()
    {
        FixedClock clock = new();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IReadOnlyList<Tile> tiles =
        [
            new Tile(
                CameraIdentifier.From(Guid.CreateVersion7()),
                Option<OverlayIdentifier>.None,
                GridPosition.From(0, 0)),
        ];
        var layout = Layout.CreateDraft(
            FabIdentifier.From("munich"),
            LayoutName.From("Line-1"),
            GridDimensions.From(1, 1),
            tiles,
            by,
            clock);
        layout.Publish(LayoutRevisionNumber.One, by, clock);
        layout.BranchDraft(by, clock);
        layout.ClearPendingEvents();
        layout.Publish(LayoutRevisionNumber.From(2), by, clock);

        return layout;
    }

    private sealed class RecordingBus : IEventBus
    {
        public List<string> Published { get; } = [];

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            Published.Add(typeof(TEvent).Name);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingBroadcaster : ILayoutLifecycleBroadcaster
    {
        public List<string> Frames { get; } = [];

        public Task PublishedAsync(LayoutRevisionPublishedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Add("Published");
            return Task.CompletedTask;
        }

        public Task ArchivedAsync(LayoutRevisionArchivedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Add("Archived");
            return Task.CompletedTask;
        }

        public Task OverlayPublishedAsync(OverlayLifecyclePublishedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task OverlayArchivedAsync(OverlayLifecycleArchivedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ResolvedOverlayTextChangedAsync(ResolvedOverlayTextChangedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task OverlayHighlightedAsync(OverlayHighlightedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task WallSceneChangedAsync(WallSceneChangedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class ScriptedCommit(Action onCommit) : ITransactionalCommit
    {
        public Task CommitAsync(CancellationToken cancellationToken)
        {
            onCommit();
            return Task.CompletedTask;
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }
}
