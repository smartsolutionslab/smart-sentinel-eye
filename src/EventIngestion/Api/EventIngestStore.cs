using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Api;

/// <summary>Stores an ingested event or refuses it, for the write routes of <see cref="EventsEndpoints"/>.</summary>
internal static class EventIngestStore
{
    /// <summary>
    /// Stores the event, then answers (spec 020 FR-001). Replaces the enqueue
    /// that answered 202 the moment the envelope was buffered.
    ///
    /// <para>
    /// <b>201, not 202.</b> 202 means "accepted for processing, outcome
    /// unknown", which is exactly the promise this feature removes — and the
    /// promise that used to be broken silently whenever the write failed
    /// afterwards. Once the row is committed before the response, 201 with a
    /// <c>Location</c> is the truthful answer, and the location resolves.
    /// </para>
    ///
    /// <para>
    /// <b>429 when the limiter is saturated</b>, not when a channel is full.
    /// These writes no longer use the channel, so without this the endpoint
    /// would quietly become "queue indefinitely and time out" — a worse answer
    /// to overload than a fast refusal, arrived at by omission (FR-013).
    /// </para>
    /// </summary>
    /// <summary>
    /// Yields the answer and, for a stored or a held event, the identifier a
    /// repeat under the same key is answered from (ADR-0142).
    /// </summary>
    internal static async Task<IdempotentOutcome> StoreOrRefuseAsync(
        IngestWriteLimiter limiter,
        IServiceScopeFactory scopeFactory,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        using var lease = limiter.TryAcquire();
        if (!lease.Acquired)
        {
            return IdempotentOutcome.NothingCreated(Results.Problem(
                title: "EVENT_INGEST_BACKPRESSURE",
                detail: "Too many events are being stored at once; please retry.",
                statusCode: StatusCodes.Status429TooManyRequests));
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var handler =
            scope.ServiceProvider.GetRequiredService<IngestEventCommandHandler>();

        try
        {
            var result =
                await handler.HandleAsync(new IngestEventCommand(envelope), cancellationToken);

            // A held event is on the record as a dead letter, so its key is spent like a stored one's.
            return result.Match(
                onSuccess: identifier => IdempotentOutcome.Created(identifier.Value, Stored(identifier.Value)),
                onFailure: error => error is IngestEventError.EventTypeHeld
                    ? IdempotentOutcome.Created(envelope.Identifier.Value, Results.Accepted())
                    : IdempotentOutcome.NothingCreated(error.ToProblem()));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The caller is told, which is the whole point: a 202 followed by
            // silence is what this replaces. Nothing has been stored and
            // nothing has been buffered, so retrying is safe and is the
            // caller's to decide. The cause stays here: the answer does not carry it.
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(EventIngestStore))
                .EventNotStored(envelope.Identifier, envelope.Fab, ex);
            return IdempotentOutcome.NothingCreated(Results.Problem(
                title: "EVENT_NOT_STORED",
                detail: "The event could not be stored and has not been accepted. Retry.",
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }
    }

    /// <summary>Answers a repeat as the first request was: a held event is a dead letter, and its row is kept.</summary>
    internal static async Task<IResult> ReplayAsync(
        IServiceScopeFactory scopeFactory, FabIdentifier fab, Guid identifier, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var held = await scope.ServiceProvider.GetRequiredService<IDeadLetterRepository>()
            .ExistingAsync([(fab, EventIdentifier.From(identifier))], cancellationToken);

        return held.Count > 0 ? Results.Accepted() : Stored(identifier);
    }

    private static IResult Stored(Guid identifier) => Results.Created($"/events/{identifier}", identifier);
}
