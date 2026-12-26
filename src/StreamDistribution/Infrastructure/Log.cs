using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMtxReconciler startup pass failed; continuing without reconcile.")]
    public static partial void ReconcilerStartupPassFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMtxReconciler shutdown wait did not observe the deferred pass finish within its bound; proceeding with shutdown anyway.")]
    public static partial void ReconcilerStopWaitDidNotComplete(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler removed orphan MediaMTX path {Path}.")]
    public static partial void ReconcilerRemovedOrphanPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to remove orphan path {Path}; will retry on next restart.")]
    public static partial void ReconcilerFailedToRemoveOrphanPath(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler re-added missing MediaMTX path {Path} -> {SourceUrl}.")]
    public static partial void ReconcilerReaddedMissingPath(this ILogger logger, MediaMtxPath path, string sourceUrl);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler found MediaMTX path {Path} already registered; it was not re-added.")]
    public static partial void ReconcilerFoundMissingPathAlreadyRegistered(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to re-add missing path {Path}; will retry on next restart.")]
    public static partial void ReconcilerFailedToReaddMissingPath(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to re-add missing MediaMTX path {Path}; it is retried in 10 minutes, or sooner if its source changes.")]
    public static partial void ReconcilerFailedToReaddMissingPathThisSweep(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler removed re-added MediaMTX path {Path}: its stream was retired during the pass.")]
    public static partial void ReconcilerRemovedRetiredReaddedPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to remove re-added MediaMTX path {Path} after its stream was retired; the next sweep retries the removal.")]
    public static partial void ReconcilerFailedToRemoveRetiredReaddedPath(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler removed re-added MediaMTX path {Path}: its stream could not be confirmed live; the next sweep retries.")]
    public static partial void ReconcilerRemovedUnconfirmedReaddedPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to remove unconfirmed re-added MediaMTX path {Path}; the next sweep removes it unless its stream is live.")]
    public static partial void ReconcilerFailedToRemoveUnconfirmedReaddedPath(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler removed MediaMTX path {Path} whose earlier removal failed: its stream is not live.")]
    public static partial void ReconcilerRemovedPendingReaddedPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sweep removed MediaMTX path {Path}: its stream is retired.")]
    public static partial void SweepRemovedRetiredPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "MediaMtxReconciler startup pass complete. Configured={Configured}, expected={Expected}, removed={Removed}, readded={Readded}.")]
    public static partial void ReconcilerStartupPassComplete(this ILogger logger, int configured, int expected, int removed, int readded);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciler repaired MediaMTX path {Path} source {ObservedSource} -> {PersistedSource}.")]
    public static partial void ReconcilerRepairedPathSource(this ILogger logger, MediaMtxPath path, string observedSource, string persistedSource);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciler failed to repair MediaMTX path {Path}; the next sweep retries.")]
    public static partial void ReconcilerFailedToRepairPathSource(this ILogger logger, Exception exception, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reconciler still cannot repair MediaMTX path {Path} ({ExceptionType} {Status}); the Warning repeats at most every 10 minutes.")]
    public static partial void ReconcilerStillFailingToRepairPathSource(this ILogger logger, MediaMtxPath path, string exceptionType, string status);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reconciler skipped MediaMTX path {Path}: path gone (404), its stream was retired during the pass.")]
    public static partial void ReconcilerRepairPathGone(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMtxReconciler source repair after the startup pass failed; the periodic sweep retries.")]
    public static partial void ReconcilerStartupSourceRepairFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list reported a pageCount that is not a 32-bit integer on page {Page}; the source repair compares only the paths read so far.")]
    public static partial void MediaMtxConfiguredSourcesPageCountUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list still reported more pages after {PageCap} pages; the source repair compares only the paths read so far.")]
    public static partial void MediaMtxConfiguredSourcesPageCapReached(this ILogger logger, int pageCap);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMTX config path list still reports a pageCount that is not a 32-bit integer (page {Page}); the source repair compares only the paths read so far, and the Warning repeats at most every 10 minutes.")]
    public static partial void MediaMtxConfiguredSourcesPageCountStillUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMTX config path list still reports more pages after {PageCap} pages; the source repair compares only the paths read so far, and the Warning repeats at most every 10 minutes.")]
    public static partial void MediaMtxConfiguredSourcesPageCapStillReached(this ILogger logger, int pageCap);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list reported a pageCount that is not a 32-bit integer on page {Page}; the startup reconcile removes orphans only among the paths read so far.")]
    public static partial void MediaMtxConfiguredPathsPageCountUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list still reported more pages after {PageCap} pages; the startup reconcile removes orphans only among the paths read so far.")]
    public static partial void MediaMtxConfiguredPathsPageCapReached(this ILogger logger, int pageCap);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list page {Page} has no items array; the source repair compares only the paths read so far.")]
    public static partial void MediaMtxConfiguredSourcesItemsUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMTX config path list still has a page without an items array (page {Page}); the source repair compares only the paths read so far, and the Warning repeats at most every 10 minutes.")]
    public static partial void MediaMtxConfiguredSourcesItemsStillUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX config path list page {Page} has no items array; the startup reconcile removes orphans only among the paths read so far.")]
    public static partial void MediaMtxConfiguredPathsItemsUnreadable(this ILogger logger, int page);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMtxSourceRepairSweep pass failed; the next tick retries.")]
    public static partial void SourceRepairSweepFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMtxSourceRepairSweep pass still failing ({ExceptionType} {Status}); the Warning repeats at most every 10 minutes.")]
    public static partial void SourceRepairSweepStillFailing(this ILogger logger, string exceptionType, string status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered MediaMTX path {Path} -> {Source}.")]
    public static partial void RegisteredMediaMtxPath(this ILogger logger, MediaMtxPath path, string source);

    [LoggerMessage(Level = LogLevel.Information, Message = "MediaMTX path {Path} was already registered; treating add as success (spec 309).")]
    public static partial void MediaMtxPathAlreadyRegistered(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Re-pointed MediaMTX path {Path} at {Source}.")]
    public static partial void RepointedMediaMtxPath(this ILogger logger, MediaMtxPath path, string source);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed MediaMTX path {Path}.")]
    public static partial void RemovedMediaMtxPath(this ILogger logger, MediaMtxPath path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying StreamDistribution EF Core migrations.")]
    public static partial void ApplyingMigrations(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "StreamDistribution migrations applied.")]
    public static partial void MigrationsApplied(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "StreamHealthWatcher started (poll every {Interval}).")]
    public static partial void StreamHealthWatcherStarted(this ILogger logger, TimeSpan interval);

    [LoggerMessage(Level = LogLevel.Error, Message = "StreamHealthWatcher poll iteration failed; will retry next tick.")]
    public static partial void StreamHealthWatcherPollFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The health of camera {Camera} could not be reported; the sweep goes on and the next one tries it again.")]
    public static partial void StreamHealthReportFailed(this ILogger logger, Guid camera, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MediaMTX health sweep failed; skipping this tick for every stream.")]
    public static partial void HealthSweepFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MediaMTX health sweep still failing ({ExceptionType} {Status}); skipping this tick for every stream. The Warning repeats at most every 10 minutes.")]
    public static partial void HealthSweepStillFailing(this ILogger logger, string exceptionType, string status);

    // Every WHEP open is refused for as long as this holds, so the exception is
    // carried: IDX20803 names the address that could not be reached and wraps the
    // transport failure that says why — DNS, refused, or TLS (spec 119 FR-005).
    [LoggerMessage(Level = LogLevel.Warning, Message = "The realm's OIDC discovery document could not be obtained; no WHEP bearer token can be checked until it can. Every viewer stays refused, and this is not a bad credential. Logged once per outage, not once per refused viewer — the recovery is logged too.")]
    public static partial void WhepIdentityProviderUnreachable(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The realm's OIDC discovery document was obtained again; WHEP bearer tokens are being checked. This closes the outage the preceding warning opened.")]
    public static partial void WhepIdentityProviderReachable(this ILogger logger);

    // Spec 270 (ADR-0160). ServiceDefaults.Log carries the REST bearer
    // pipeline's copy of this same message; that one is internal to its own
    // assembly, so WhepAuthValidator needs its own (no project shares its
    // Log class across assembly boundaries — CapturingLogger's doc comment
    // records the same choice for tests). Debug, not Information (phase-6
    // review): this is WHEP media setup, where a revoked kiosk's reconnect
    // loop retries the refusal continuously, and every retry would
    // otherwise log at a level nobody filters out.
    [LoggerMessage(Level = LogLevel.Debug, Message = "Refused a token for '{ClientId}': its client was disabled after the token was minted (ADR-0160).")]
    public static partial void TokenRefusedAsRevoked(this ILogger logger, string clientId);
}
