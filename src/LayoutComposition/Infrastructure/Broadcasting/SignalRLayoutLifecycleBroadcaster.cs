using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

/// <summary>
/// SignalR-backed implementation of
/// <see cref="ILayoutLifecycleBroadcaster"/>. Broadcasts to the fab
/// group: every connection holding that fab, i.e. any caller with
/// <c>sse.layouts.read</c> (in production, the kiosk) — see spec 017
/// FR-008 and spec 014 FR-015 below; ADR-0145 decides the client-side
/// complement (the kiosk discards a frame whose fab doesn't match the
/// displayed layout's). Failures are best-effort — the kiosk's
/// reconnect-and-reconcile path (spec 003 FR-012) is the safety net so a
/// dropped frame never leaves a kiosk staring at an archived layout.
/// </summary>
public sealed class SignalRLayoutLifecycleBroadcaster(
    IHubContext<LayoutLifecycleHub, ILayoutLifecycleClient> hub,
    ILogger<SignalRLayoutLifecycleBroadcaster> logger)
    : ILayoutLifecycleBroadcaster
{
    public async Task PublishedAsync(LayoutRevisionPublishedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        LayoutRevisionPublishedHubMessage message = new(
            Layout: notification.Layout.Value,
            RevisionNumber: notification.RevisionNumber.Value,
            Name: notification.Name.Value,
            PublishedAt: notification.PublishedAt);

        await BroadcastAsync(
            // Group, not All: a layout belongs to one fab, so only that fab's
            // screens are told it was published (spec 017 FR-008). Same
            // mechanism the resolved-text and highlight pushes already use.
            () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(notification.Fab.Value))
                .LayoutRevisionPublished(message),
            ex => logger.LayoutRevisionPublishedBroadcastFailed(ex, notification.Layout, notification.RevisionNumber));
    }

    public async Task ArchivedAsync(LayoutRevisionArchivedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        LayoutRevisionArchivedHubMessage message = new(
            Layout: notification.Layout.Value,
            RevisionNumber: notification.RevisionNumber.Value,
            ArchivedAt: notification.ArchivedAt);

        await BroadcastAsync(
            // Group, not All — same reason as the published frame above.
            () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(notification.Fab.Value))
                .LayoutRevisionArchived(message),
            ex => logger.LayoutRevisionArchivedBroadcastFailed(ex, notification.Layout, notification.RevisionNumber));
    }

    public async Task OverlayPublishedAsync(OverlayLifecyclePublishedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();
        OverlayRevisionPublishedHubMessage message = new(
            Overlay: notification.Overlay,
            RevisionNumber: notification.RevisionNumber,
            Name: notification.Name,
            Elements: [.. notification.Elements.Select(element => new OverlayElementHubEntry(
                element.Kind, element.Color, element.NormalizedX, element.NormalizedY, element.NormalizedWidth, element.NormalizedHeight, element.Text, element.FontSizePx))],
            PublishedAt: notification.PublishedAt,
            Publication: notification.Publication);

        // One send per fab that references the overlay (FR-010), and none at
        // all when nothing does (FR-011) — the loop simply has nothing to
        // iterate, rather than sending to an empty group.
        foreach (var fab in notification.Fabs)
        {
            await BroadcastAsync(
                () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(fab.Value))
                    .OverlayRevisionPublished(message),
                ex => logger.OverlayRevisionPublishedBroadcastFailed(ex, notification.Overlay, notification.RevisionNumber));
        }
    }

    public async Task OverlayArchivedAsync(OverlayLifecycleArchivedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        OverlayRevisionArchivedHubMessage message = new(
            Overlay: notification.Overlay,
            RevisionNumber: notification.RevisionNumber,
            ArchivedAt: notification.ArchivedAt,
            Publication: notification.Publication);

        // Per fab, and nothing for an empty set — as the published frame above.
        foreach (var fab in notification.Fabs)
        {
            await BroadcastAsync(
                () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(fab.Value))
                    .OverlayRevisionArchived(message),
                ex => logger.OverlayRevisionArchivedBroadcastFailed(ex, notification.Overlay, notification.RevisionNumber));
        }
    }

    public async Task ResolvedOverlayTextChangedAsync(ResolvedOverlayTextChangedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        ResolvedOverlayTextChangedHubMessage message = new(
            Overlay: notification.Overlay,
            Fab: notification.Fab,
            Texts: [.. notification.Texts.Select(pair => new ResolvedOverlayTextHubEntry(pair.Template, pair.Resolved))],
            Version: notification.Version);

        // Group, not All: the resolved text belongs to one fab (FR-015).
        // SignalR drops a send to a group nobody has joined, so a fab with no
        // screens connected costs nothing.
        await BroadcastAsync(
            () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(notification.Fab))
                .ResolvedOverlayTextChanged(message),
            ex => logger.ResolvedOverlayTextChangedBroadcastFailed(ex, notification.Overlay, notification.Version));
    }

    public async Task OverlayHighlightedAsync(OverlayHighlightedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        OverlayHighlightChangedHubMessage message = new(
            Overlay: notification.Overlay,
            Fab: notification.Fab,
            DurationMs: notification.DurationMs);

        await BroadcastAsync(
            // Group, not All — same reason as the resolved-text push above.
            () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(notification.Fab))
                .OverlayHighlightChanged(message),
            ex => logger.OverlayHighlightChangedBroadcastFailed(ex, notification.Overlay, notification.DurationMs));
    }

    public async Task WallSceneChangedAsync(WallSceneChangedNotification notification, CancellationToken cancellationToken)
    {
        Ensure.That(notification).IsNotNull();

        WallSceneChangedHubMessage message = new(
            Wall: notification.Wall.Value,
            Showing: notification.Showing.Value,
            SceneVersion: notification.SceneVersion.Value);

        await BroadcastAsync(
            // Group, not All — same reason as every other frame above.
            () => hub.Clients.Group(LayoutLifecycleHub.FabGroup(notification.Fab.Value))
                .WallSceneChanged(message),
            ex => logger.WallSceneChangedBroadcastFailed(ex, notification.Wall, notification.SceneVersion));
    }

    // Best-effort broadcast: a transient hub failure is logged and swallowed
    // so a dropped frame never breaks the write that triggered it (FR-012
    // reconnect-and-reconcile is the safety net). Cancellation is never
    // swallowed — it propagates so the caller's token still wins.
    private static async Task BroadcastAsync(Func<Task> send, Action<Exception> onFailure)
    {
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onFailure(ex);
        }
    }
}
