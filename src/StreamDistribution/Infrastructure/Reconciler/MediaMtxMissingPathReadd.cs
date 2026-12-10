using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;

internal sealed class MediaMtxMissingPathReadd(ILogger logger, TimeProvider timeProvider)
{
    private readonly Dictionary<MediaMtxPath, WarningRepeatGate<ReaddFailure>> gates = [];

    public async Task<int> ReaddAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        Ensure.That(gateway).IsNotNull();
        Ensure.That(snapshot).IsNotNull();

        var present = (await gateway.GetAllPathsHealthAsync(cancellationToken)).Keys.ToHashSet();
        var live = await snapshot.ListLiveSourcesAsync(cancellationToken);

        HashSet<MediaMtxPath> refused = [];
        var readded = 0;
        foreach (var (path, source) in live)
        {
            if (present.Contains(path))
            {
                continue;
            }

            try
            {
                await gateway.AddPathAsync(path, source.Value, cancellationToken);
            }
            catch (HttpRequestException refusal) when (refusal.StatusCode == HttpStatusCode.BadRequest)
            {
                refused.Add(path);
                LogRefusal(path, refusal);
                continue;
            }

            var committed = await ConfirmAsync(gateway, snapshot, path, cancellationToken);
            if (!committed.HasValue)
            {
                continue;
            }

            logger.ReconcilerReaddedMissingPath(path, UrlRedaction.ToOrigin(source.Value));
            readded++;
        }

        foreach (var path in gates.Keys.Where(path => !refused.Contains(path)).ToList())
        {
            gates.Remove(path);
        }

        return readded;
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

    private void LogRefusal(MediaMtxPath path, HttpRequestException refusal)
    {
        ReaddFailure outcome = new(refusal.GetType(), refusal.StatusCode, refusal.HttpRequestError);
        if (!gates.TryGetValue(path, out var gate))
        {
            gate = new WarningRepeatGate<ReaddFailure>(timeProvider);
            gates[path] = gate;
        }

        if (gate.ShouldWarn(outcome))
        {
            logger.ReconcilerFailedToReaddMissingPathThisSweep(refusal, path);
            return;
        }

        var status = outcome.Status.HasValue
            ? ((int)outcome.Status.Value).ToString(CultureInfo.InvariantCulture)
            : "-";
        logger.ReconcilerStillFailingToReaddMissingPath(path, outcome.ExceptionType.Name, status);
    }

    private readonly record struct ReaddFailure(Type ExceptionType, HttpStatusCode? Status, HttpRequestError? Error);
}
