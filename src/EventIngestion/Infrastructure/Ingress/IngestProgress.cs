namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// Since when this process has not been listening for events, and since when events have been waiting without one of
/// them being stored or recorded. Read by <see cref="IngestHealthCheck"/>.
/// </summary>
public sealed class IngestProgress(TimeProvider time)
{
    private readonly Lock gate = new();
    private DateTimeOffset? deafSince = time.GetUtcNow();
    private DateTimeOffset? waitingSince;

    public TimeSpan NotListeningFor => Elapsed(ref deafSince);

    public TimeSpan NothingReleasedFor => Elapsed(ref waitingSince);

    public void ListeningChanged(bool listening)
    {
        lock (gate)
        {
            deafSince = listening ? null : deafSince ?? time.GetUtcNow();
        }
    }

    public void EventsWaiting()
    {
        lock (gate)
        {
            waitingSince ??= time.GetUtcNow();
        }
    }

    public void EventReleased()
    {
        lock (gate)
        {
            waitingSince = time.GetUtcNow();
        }
    }

    public void NothingWaiting()
    {
        lock (gate)
        {
            waitingSince = null;
        }
    }

    private TimeSpan Elapsed(ref DateTimeOffset? since)
    {
        lock (gate)
        {
            return since is { } start ? time.GetUtcNow() - start : TimeSpan.Zero;
        }
    }
}
