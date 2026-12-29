using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

/// <summary>
/// A dead letter announces nothing — no domain event, no integration event — so
/// spec 021's guarantee has nothing to protect here.
///
/// <para>
/// It commits through the same seam as every other repository anyway. The
/// alternative was an exemption in the architecture rule that keeps the
/// guarantee true (FR-007), and an exemption list is a thing that rots: the
/// next repository added by copying this one would inherit the exemption
/// without inheriting the reason. Flushing an empty outbox costs nothing, and
/// if this aggregate ever does raise an event it is already correct.
/// </para>
/// </summary>
public sealed class DeadLetterRepository(
    EventIngestionDbContext dbContext,
    ITransactionalCommit commit) : IDeadLetterRepository
{
    private const int PromotionBatchSize = 10_000;

    public void Add(DeadLetter deadLetter)
    {
        Ensure.That(deadLetter).IsNotNull();
        dbContext.DeadLetters.Add(deadLetter);
    }

    public Task SaveAsync(CancellationToken cancellationToken) =>
        commit.CommitAsync(cancellationToken);

    public async Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
        IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
        CancellationToken cancellationToken)
    {
        Ensure.That(candidates).IsNotNull();

        if (candidates.Count == 0)
        {
            return new HashSet<(FabIdentifier Fab, EventIdentifier Identifier)>();
        }

        // The two lists test a superset of the pairs; the exact pairs are narrowed in memory below.
        FabIdentifier?[] fabs = [.. candidates.Select(candidate => candidate.Fab).Distinct()];
        EventIdentifier?[] identifiers = [.. candidates.Select(candidate => candidate.Identifier)];

        var found = await dbContext.DeadLetters
            .Where(deadLetter => fabs.Contains(deadLetter.Fab) && identifiers.Contains(deadLetter.Event))
            .Select(deadLetter => new { deadLetter.Fab, deadLetter.Event })
            .ToArrayAsync(cancellationToken);

        var wanted = candidates.ToHashSet();
        return found
            .Select(row => (Fab: row.Fab!, Identifier: row.Event!.Value))
            .Where(wanted.Contains)
            .ToHashSet();
    }

    // In batches that commit on their own: one update over millions of rows runs into the command
    // timeout, rolls back, and every retry would do the same.
    public async Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken)
    {
        // Unordered on purpose: any order makes each batch walk past the rows already promoted.
        var batch = dbContext.DeadLetters
            .Where(deadLetter =>
                deadLetter.Fab == fab
                && deadLetter.Kind == kind
                && deadLetter.Reason == DeadLetterReason.UnknownEventType
                && deadLetter.State == HoldState.Held)
            .Take(PromotionBatchSize);

        var total = 0;
        int promoted;
        do
        {
            promoted = await batch.ExecuteUpdateAsync(
                setters => setters.SetProperty(deadLetter => deadLetter.State, HoldState.Promoted),
                cancellationToken);
            total += promoted;
        }
        while (promoted == PromotionBatchSize);

        return total;
    }
}
