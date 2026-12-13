using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SmartSentinelEye.LayoutComposition.Application.EventHandlers;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Layout.Events;
using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

/// <summary>
/// A lost version race is only one way for a layout write to fail after its
/// announcements were captured. An aborted request, a constraint, a dropped
/// connection or a capture that throws half-way must leave no frame either.
/// </summary>
public class LayoutRepositoryFailedCommitFrameTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(nameof(OperationCanceledException))]
    [InlineData(nameof(TaskCanceledException))]
    public async Task A_commit_cancelled_by_an_aborted_request_sends_no_frame(string cancellation)
    {
        Exception failure = cancellation == nameof(TaskCanceledException)
            ? new TaskCanceledException("The request was aborted.")
            : new OperationCanceledException("The request was aborted.");
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => throw failure);
        var repository = RepositoryFor(ALayoutWhosePublishSupersedesRevisionOne(), new RecordingBus(), broadcaster, commit);

        var thrown = await Record.ExceptionAsync(() => repository.SaveAsync(CancellationToken.None));

        thrown.ShouldBeSameAs(failure);
        broadcaster.Frames.ShouldBeEmpty("an aborted request never wrote the revision its frame announces");
    }

    [Fact]
    public async Task A_request_aborted_between_the_two_announcements_sends_no_frame()
    {
        using CancellationTokenSource aborted = new();
        RecordingBus bus = new(onCapture: count =>
        {
            if (count == 1)
            {
                aborted.Cancel();
            }
        });
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => { });
        var repository = RepositoryFor(ALayoutWhosePublishSupersedesRevisionOne(), bus, broadcaster, commit);

        await Should.ThrowAsync<OperationCanceledException>(() => repository.SaveAsync(aborted.Token));

        commit.Calls.ShouldBe(0);
        broadcaster.Frames.ShouldBeEmpty("the abort reached the write before its commit, so the archive it announces never happened");
    }

    [Theory]
    [InlineData(nameof(DbUpdateException))]
    [InlineData(nameof(NpgsqlException))]
    [InlineData(nameof(TimeoutException))]
    public async Task A_commit_that_fails_for_a_reason_other_than_concurrency_sends_no_frame(string reason)
    {
        Exception failure = reason switch
        {
            nameof(DbUpdateException) => new DbUpdateException(
                "duplicate key value violates unique constraint \"ux_layouts_fab_name_active\""),
            nameof(NpgsqlException) => new NpgsqlException("Exception while reading from stream"),
            _ => new TimeoutException("The operation has timed out."),
        };
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => throw failure);
        var repository = RepositoryFor(ALayoutWhosePublishSupersedesRevisionOne(), new RecordingBus(), broadcaster, commit);

        var thrown = await Should.ThrowAsync<Exception>(() => repository.SaveAsync(CancellationToken.None));

        thrown.ShouldBeSameAs(failure);
        broadcaster.Frames.ShouldBeEmpty($"a commit that failed with {reason} wrote nothing a frame could announce");
    }

    [Fact]
    public async Task A_save_whose_second_announcement_cannot_be_captured_sends_no_frame_for_the_first()
    {
        InvalidOperationException failure = new("The outbox refused the envelope.");
        RecordingBus bus = new(onCapture: count =>
        {
            if (count == 2)
            {
                throw failure;
            }
        });
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => { });
        var repository = RepositoryFor(ALayoutWhosePublishSupersedesRevisionOne(), bus, broadcaster, commit);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => repository.SaveAsync(CancellationToken.None));

        thrown.ShouldBeSameAs(failure);
        commit.Calls.ShouldBe(0);
        broadcaster.Frames.ShouldBeEmpty("the write failed before its commit, so revision one was never archived");
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("revert")]
    public async Task An_archive_or_a_revert_that_loses_the_version_race_sends_no_frame(string operation)
    {
        RecordingBroadcaster broadcaster = new();
        ScriptedCommit commit = new(() => throw new DbUpdateConcurrencyException());
        var repository = RepositoryFor(ALayoutLeavingRevisionOne(operation), new RecordingBus(), broadcaster, commit);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => repository.SaveAsync(CancellationToken.None));

        broadcaster.Frames.ShouldBeEmpty(
            $"a lost {operation} leaves revision one Published, and its Archived frame would send every cell showing it back to the picker");
    }

    private static LayoutRepository RepositoryFor(
        Layout layout,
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
        dbContext.Layouts.Add(layout);

        return new LayoutRepository(dbContext, commit, new DomainEventDispatcher(services));
    }

    private static Layout ALayoutWhosePublishSupersedesRevisionOne()
    {
        var (layout, by, clock) = ALayoutWithRevisionOnePublished();
        layout.BranchDraft(by, clock);
        layout.ClearPendingEvents();
        layout.Publish(LayoutRevisionNumber.From(2), by, clock);

        return layout;
    }

    private static Layout ALayoutLeavingRevisionOne(string operation)
    {
        var (layout, by, clock) = ALayoutWithRevisionOnePublished();
        layout.ClearPendingEvents();
        if (operation == "revert")
        {
            layout.Revert(LayoutRevisionNumber.One, by, clock);
        }
        else
        {
            layout.ArchiveRevision(LayoutRevisionNumber.One, by, clock);
        }

        layout.PendingEvents.ShouldHaveSingleItem().ShouldBeOfType<LayoutRevisionArchivedDomainEvent>();

        return layout;
    }

    private static (Layout Layout, OperatorIdentifier By, IClock Clock) ALayoutWithRevisionOnePublished()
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

        return (layout, by, clock);
    }

    private sealed class RecordingBus(Action<int>? onCapture = null) : IEventBus
    {
        private int captured;

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            // Mirrors OutboxEventBus: a cancelled request refuses the capture.
            cancellationToken.ThrowIfCancellationRequested();
            captured++;
            onCapture?.Invoke(captured);

            return Task.CompletedTask;
        }
    }

    private sealed class RecordingBroadcaster : ILayoutLifecycleBroadcaster
    {
        public List<string> Frames { get; } = [];

        public Task PublishedAsync(LayoutRevisionPublishedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Add($"Published({notification.RevisionNumber.Value})");
            return Task.CompletedTask;
        }

        public Task ArchivedAsync(LayoutRevisionArchivedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Add($"Archived({notification.RevisionNumber.Value})");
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
        public int Calls { get; private set; }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Calls++;
            onCommit();
            return Task.CompletedTask;
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }
}
