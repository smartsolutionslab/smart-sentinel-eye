using System.Net;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;

internal sealed class MediaMtxMissingPathReadd(ILogger logger, TimeProvider timeProvider)
{
    private static readonly TimeSpan RefusalWindow = TimeSpan.FromMinutes(10);

    private readonly Dictionary<MediaMtxPath, Refusal> refusals = [];
    private readonly HashSet<MediaMtxPath> pendingTakeBacks = [];
    private readonly HashSet<MediaMtxPath> stillRefused = [];

    public async Task<int> ReaddAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        Ensure.That(gateway).IsNotNull();
        Ensure.That(snapshot).IsNotNull();

        // ADR-0161: a retired stream's leftover path goes before any path comes back
        await RetryPendingTakeBacksAsync(gateway, snapshot, cancellationToken);

        // MediaMTX before the database: a stream's row is committed before its path is
        // added, so a path seen here without a live stream really is orphaned.
        var present = (await gateway.GetAllPathsHealthAsync(cancellationToken)).Keys.ToHashSet();
        var live = await snapshot.ListLiveSourcesAsync(cancellationToken);

        stillRefused.Clear();
        var readded = 0;
        foreach (var (path, source) in live)
        {
            if (!present.Contains(path)
                && await ReaddOneAsync(gateway, snapshot, (path, source), cancellationToken))
            {
                readded++;
            }
        }

        foreach (var path in refusals.Keys.Where(path => !stillRefused.Contains(path)).ToList())
        {
            refusals.Remove(path);
        }

        foreach (var path in present.Where(path => !live.ContainsKey(path)))
        {
            await gateway.RemovePathAsync(path, cancellationToken);
            logger.ReconcilerRemovedOrphanPath(path);
        }

        return readded;
    }

    private async Task RetryPendingTakeBacksAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        foreach (var path in pendingTakeBacks.ToList())
        {
            var committed = await snapshot.ReadCommittedSourceAsync(path, cancellationToken);
            if (!committed.HasValue)
            {
                await gateway.RemovePathAsync(path, cancellationToken);
                logger.ReconcilerRemovedPendingReaddedPath(path);
            }

            pendingTakeBacks.Remove(path);
        }
    }

    private async Task<bool> ReaddOneAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        (MediaMtxPath Path, StreamSourceUrl Source) live,
        CancellationToken cancellationToken)
    {
        var (path, source) = live;
        if (refusals.TryGetValue(path, out var refusal)
            && refusal.Source == source
            && timeProvider.GetElapsedTime(refusal.RefusedAt) < RefusalWindow)
        {
            stillRefused.Add(path);
            return false;
        }

        PathRegistration registration;
        try
        {
            registration = await gateway.AddPathAsync(path, source.Value, cancellationToken);
        }
        catch (HttpRequestException failure) when (failure.StatusCode == HttpStatusCode.BadRequest)
        {
            refusals[path] = new Refusal(source, timeProvider.GetTimestamp());
            stillRefused.Add(path);
            logger.ReconcilerFailedToReaddMissingPathThisSweep(failure, path);
            return false;
        }

        // Not ours to take back: whoever registered it owns its removal.
        if (registration == PathRegistration.AlreadyRegistered)
        {
            logger.ReconcilerFoundMissingPathAlreadyRegistered(path);
            return true;
        }

        var committed = await ConfirmAsync(gateway, snapshot, path, cancellationToken);
        if (!committed.HasValue)
        {
            return false;
        }

        logger.ReconcilerReaddedMissingPath(path, UrlRedaction.ToOrigin(source.Value));
        return true;
    }

    private async Task<Option<StreamSourceUrl>> ConfirmAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        MediaMtxPath path,
        CancellationToken cancellationToken)
    {
        Option<StreamSourceUrl> committed;
        try
        {
            committed = await snapshot.ReadCommittedSourceAsync(path, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await TakeBackAsync(gateway, path, unconfirmed: true, cancellationToken);
            throw;
        }

        if (!committed.HasValue)
        {
            await TakeBackAsync(gateway, path, unconfirmed: false, cancellationToken);
        }

        return committed;
    }

    private async Task TakeBackAsync(
        IRtspGateway gateway,
        MediaMtxPath path,
        bool unconfirmed,
        CancellationToken cancellationToken)
    {
        try
        {
            await gateway.RemovePathAsync(path, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            pendingTakeBacks.Add(path);
            if (unconfirmed)
            {
                logger.ReconcilerFailedToRemoveUnconfirmedReaddedPath(failure, path);
            }
            else
            {
                logger.ReconcilerFailedToRemoveRetiredReaddedPath(failure, path);
            }

            return;
        }

        if (unconfirmed)
        {
            logger.ReconcilerRemovedUnconfirmedReaddedPath(path);
        }
        else
        {
            logger.ReconcilerRemovedRetiredReaddedPath(path);
        }
    }

    private readonly record struct Refusal(StreamSourceUrl Source, long RefusedAt);
}
