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
        var retirable = existing.HasValue ? existing : ProvisionForRetirement(command);

        if (!retirable.HasValue)
        {
            return Success(Option<StreamIdentifier>.None);
        }

        var stream = retirable.Value;

        stream.Retire(clock);

        // Saved before the path is touched, and that order is the whole of
        // FR-008a on this side. The row reaching its terminal state is what
        // stops the health watcher sweeping it; the path removal is cleanup. Do
        // it the other way round and a failed save leaves MediaMTX without the
        // path while the row is still live, so the watcher probes a path that no
        // longer exists and announces about it forever — worse than not having
        // retired at all.
        await streams.SaveAsync(cancellationToken);

        if (!existing.HasValue)
        {
            logger.RecordedEarlyRetirement(camera);
        }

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

    // ADR-0208: the row is what stops a registration still on its way from going live.
    private Option<Stream> ProvisionForRetirement(RetireStreamCommand command)
    {
        var (camera, fab, rtspSourceUrl, retiredBy) = command;

        if (!rtspSourceUrl.HasValue)
        {
            logger.NoStreamToRetire(camera);
            return Option<Stream>.None;
        }

        StreamSourceUrl sourceUrl;
        try
        {
            sourceUrl = StreamSourceUrl.From(rtspSourceUrl.Value);
        }
        catch (ArgumentException)
        {
            logger.EarlyRetirementNotRecorded(camera);
            return Option<Stream>.None;
        }

        var stream = Stream.Provision(fab, camera, sourceUrl, retiredBy, clock);
        streams.Add(stream);

        return Option<Stream>.Some(stream);
    }
}
