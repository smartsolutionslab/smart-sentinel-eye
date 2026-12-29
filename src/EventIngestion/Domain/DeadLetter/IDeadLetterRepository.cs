using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Domain.DeadLetter;

public interface IDeadLetterRepository
{
    void Add(DeadLetter deadLetter);

    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Which of <paramref name="candidates"/> already have a dead letter, whatever its reason or state.
    /// </summary>
    Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
        IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks every <see cref="HoldState.Held"/>,
    /// <see cref="DeadLetterReason.UnknownEventType"/> row for
    /// <paramref name="fab"/> and <paramref name="kind"/> as
    /// <see cref="HoldState.Promoted"/>, a limited number at a time. A call that
    /// breaks off keeps what it promoted, and the next one continues. Returns the
    /// number of rows promoted.
    /// </summary>
    Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken);
}
