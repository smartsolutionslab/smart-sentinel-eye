using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;

public sealed class RetireStreamCommandHandler(
    IStreamRepository streams,
    IRtspGateway rtsp,
    IClock clock,
    ILogger<RetireStreamCommandHandler> logger)
    : ICommandHandler<RetireStreamCommand, Result<Option<StreamIdentifier>, RetireStreamError>>
{
    public async Task<Result<Option<StreamIdentifier>, RetireStreamError>> HandleAsync(
        RetireStreamCommand command,
        CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        var camera = command.Camera;

        var existing = await streams.GetByCameraAsync(camera, cancellationToken);

        if (!existing.HasValue)
        {
            logger.NoStreamToRetire(camera);
            return Success(Option<StreamIdentifier>.None);
        }

        var stream = existing.Value;

        stream.Retire(clock);

        // Saved before the path is touched, and that order is the whole of
        // FR-008a on this side. The row reaching its terminal state is what
        // stops the health watcher sweeping it; the path removal is cleanup. Do
        // it the other way round and a failed save leaves MediaMTX without the
        // path while the row is still live, so the watcher probes a path that no
        // longer exists and announces about it forever — worse than not having
        // retired at all.
        await streams.SaveAsync(cancellationToken);

        try
        {
            await rtsp.RemovePathAsync(stream.Path, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Any exception: a timeout or an open circuit is not an HttpRequestException.
            // The retirement is already durable; the periodic sweep removes the path.
            logger.PathRemovalFailed(ex, camera);
            return Failure(RetireStreamFailures.RtspGatewayUnavailable(ex.Message));
        }

        logger.RetiredStream(stream.Id, camera, stream.Path);

        return Success(Option<StreamIdentifier>.Some(stream.Id));
    }
}
