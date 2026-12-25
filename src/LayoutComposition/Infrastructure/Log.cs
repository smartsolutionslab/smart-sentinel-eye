using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Wall;

namespace SmartSentinelEye.LayoutComposition.Infrastructure;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Applying LayoutComposition EF Core migrations.")]
    public static partial void ApplyingMigrations(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "LayoutComposition migrations applied.")]
    public static partial void MigrationsApplied(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for LayoutRevisionPublished({Layout},{Revision}) failed; reconcile-on-reconnect will recover.")]
    public static partial void LayoutRevisionPublishedBroadcastFailed(this ILogger logger, Exception exception, LayoutIdentifier layout, LayoutRevisionNumber revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for LayoutRevisionArchived({Layout},{Revision}) failed; reconcile-on-reconnect will recover.")]
    public static partial void LayoutRevisionArchivedBroadcastFailed(this ILogger logger, Exception exception, LayoutIdentifier layout, LayoutRevisionNumber revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for OverlayRevisionPublished({Overlay},{Revision}) failed; reconcile-on-reconnect will recover.")]
    public static partial void OverlayRevisionPublishedBroadcastFailed(this ILogger logger, Exception exception, Guid overlay, int revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for OverlayRevisionArchived({Overlay},{Revision}) failed; reconcile-on-reconnect will recover.")]
    public static partial void OverlayRevisionArchivedBroadcastFailed(this ILogger logger, Exception exception, Guid overlay, int revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for ResolvedOverlayTextChanged({Overlay}, v{Version}) failed; reconcile-on-reconnect will recover.")]
    public static partial void ResolvedOverlayTextChangedBroadcastFailed(this ILogger logger, Exception exception, Guid overlay, long version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for OverlayHighlightChanged({Overlay}, {DurationMs} ms) failed; reconcile-on-reconnect will recover.")]
    public static partial void OverlayHighlightChangedBroadcastFailed(this ILogger logger, Exception exception, Guid overlay, int durationMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SignalR broadcast for WallSceneChanged({Wall}, v{SceneVersion}) failed; reconcile-on-reconnect will recover.")]
    public static partial void WallSceneChangedBroadcastFailed(this ILogger logger, Exception exception, WallIdentifier wall, SceneVersion sceneVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "Built the {MessageType} relay handler at start-up in {ElapsedMilliseconds} ms.")]
    public static partial void RelayHandlerBuiltAtStartup(this ILogger logger, string messageType, long elapsedMilliseconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "CameraCatalog gave no answer about the cameras in fab {Fab}; the layout is not saved.")]
    public static partial void CameraCatalogGaveNoAnswer(this ILogger logger, Exception exception, FabIdentifier fab);
}
