using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.ServiceDefaults.Idempotency;

/// <summary>
/// Postgres-backed <see cref="IIdempotencyStore"/> against a context's own
/// schema (ADR-0142), for the same reason the Wolverine outbox lives there —
/// there is no shared database, and inventing one for this would be a larger
/// deviation than the problem warrants.
///
/// <para>
/// Generic over the <see cref="DbContext"/> because the SQL is the only thing
/// this class contains and none of it is context-specific. Identity wrote the
/// first copy; six more were about to be written by hand before it was clear
/// they would differ in nothing but a type parameter. Register it as
/// <c>AddScoped&lt;IIdempotencyStore, IdempotencyStore&lt;XDbContext&gt;&gt;()</c>
/// and add <see cref="IdempotencyKeyTable"/>'s DDL in a migration.
/// </para>
///
/// <para>
/// Raw SQL rather than the change tracker, following
/// <c>VariableValueRequestDedupStore</c>. The claim has to be atomic against
/// concurrent retries of the same key, and <c>INSERT ... ON CONFLICT</c> is the
/// database doing that in one statement; an EF read-then-write would race
/// exactly the request pair this mechanism exists for.
/// </para>
/// </summary>
public sealed class IdempotencyStore<TDbContext>(TDbContext dbContext) : IIdempotencyStore
    where TDbContext : DbContext
{
    // #2290 US1. On conflict, a plain DO NOTHING left a dead attempt's
    // reservation wedged forever: nothing ever cleared resource_identifier
    // IS NULL for a process that crashed between reserve and complete. The
    // DO UPDATE below reclaims such a row for the caller attempting it now
    // — guarded to a stale, still-unfinished row only, never a completed
    // one (ADR-0142 §Consequences; the same resource_identifier IS NULL
    // guard ReleaseAsync already carries below).
    //
    // SET reserved_at = NOW() is not bookkeeping — it is what keeps the
    // reclaim atomic against a second concurrent reclaimer. Postgres
    // serializes the two attempts on the row's lock; the winner's UPDATE
    // commits first and bumps reserved_at to NOW(), so the loser's own
    // WHERE re-evaluates against that just-bumped timestamp, no longer
    // satisfies "< NOW() - StaleAfter", and it gets 0 rows back — falling
    // through to the InProgress path below exactly as it would for any
    // other live attempt. Without this SET, both requests would match and
    // both would run the work, which is the exact double-application
    // ADR-0142 exists to prevent.
    private const string ClaimSql =
        """
        INSERT INTO idempotency_key (key, endpoint, caller, fab, request_fingerprint, reserved_at)
        VALUES ({0}, {1}, {2}, {3}, {4}, NOW())
        ON CONFLICT (key, endpoint, caller) DO UPDATE
           SET reserved_at = NOW(),
               fab = EXCLUDED.fab,
               request_fingerprint = EXCLUDED.request_fingerprint
         WHERE idempotency_key.resource_identifier IS NULL
           AND idempotency_key.reserved_at < NOW() - {5}
        RETURNING reserved_at AS "Value";
        """;

    private const string ReadBindingSql =
        """
        SELECT resource_identifier AS "ResourceIdentifier",
               fab AS "Fab",
               request_fingerprint AS "RequestFingerprint",
               resource_version AS "ResourceVersion"
        FROM idempotency_key
        WHERE key = {0} AND endpoint = {1} AND caller = {2};
        """;

    public async Task<IdempotencyReservation> BeginAsync(
        IdempotencyScope scope, CancellationToken cancellationToken)
    {
        Ensure.That(scope).IsNotNull();

        var claimed = await ClaimAsync(scope, cancellationToken);

        if (claimed.Length == 1)
        {
            return IdempotencyReservation.ReservedAs(new IdempotencyClaim(scope, claimed[0]));
        }

        // Someone else holds the key. Whether they finished is the whole
        // question: a completed row replays, an unfinished one is the retry
        // racing the attempt that provoked it — but first, whether that row
        // is even an answer to *this* request at all (spec 302 I2).
        var existing = await ReadBindingAsync(scope, cancellationToken);

        // Empty means the holder released it between our insert and this read.
        // Reporting in-progress rather than reserved keeps this caller honest:
        // it does not own the key, so it must claim it again rather than assume.
        if (existing.Length == 0)
        {
            return IdempotencyReservation.InProgress;
        }

        return Classify(scope, existing[0]);
    }

    private async Task<DateTime[]> ClaimAsync(IdempotencyScope scope, CancellationToken cancellationToken)
    {
        // Spec 302 (#2424/#2492). A typed parameter, not a bare `null`: an
        // untyped null in the raw-SQL parameter array cannot be type-inferred
        // against the fab column, and Npgsql throws rather than guessing.
        NpgsqlParameter fabParameter = new("fab", NpgsqlDbType.Varchar)
        {
            Value = scope.Fab.Match<object>(some: value => value, none: static () => DBNull.Value),
        };

        // #2491. SqlQueryRaw, not ExecuteSqlRawAsync, because the INSERT ...
        // RETURNING in ClaimSql is the fencing token itself — the value this
        // claim wrote and the only value CompleteAsync/ReleaseAsync will later
        // accept back. No LINQ operator follows: ToArrayAsync is the
        // non-composing terminal EF already uses in ReadBindingAsync, so
        // there is nothing here for EF to wrap the RETURNING statement in.
        return await dbContext.Database
            .SqlQueryRaw<DateTime>(
                ClaimSql,
                scope.Key.Value,
                scope.Endpoint,
                scope.Caller,
                fabParameter,
                scope.Fingerprint.Value,
                IdempotencyReclamation.StaleAfter)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<StoredBinding[]> ReadBindingAsync(IdempotencyScope scope, CancellationToken cancellationToken) =>
        await dbContext.Database
            .SqlQueryRaw<StoredBinding>(
                ReadBindingSql,
                scope.Key.Value,
                scope.Endpoint,
                scope.Caller)
            .ToArrayAsync(cancellationToken);

    private static IdempotencyReservation Classify(IdempotencyScope scope, StoredBinding row)
    {
        // Spec 302 (#2424/#2492) I2/I3, checked before completed/in-progress:
        // a mismatched row — including one with a NULL stored fingerprint, a
        // legacy row that fails closed — is refused at once, whether it is
        // still running or already finished. Waiting on it, then replaying it,
        // would hand this caller another request's answer.
        var fabMatches = scope.Fab.Match(
            some: value => string.Equals(row.Fab, value, StringComparison.Ordinal),
            none: () => row.Fab is null);
        var fingerprintMatches = row.RequestFingerprint is { } storedFingerprint
            && string.Equals(storedFingerprint, scope.Fingerprint.Value, StringComparison.Ordinal);

        if (!fabMatches || !fingerprintMatches)
        {
            return IdempotencyReservation.Mismatched;
        }

        if (row.ResourceIdentifier is not { } identifier)
        {
            return IdempotencyReservation.InProgress;
        }

        return IdempotencyReservation.CompletedWith(
            identifier,
            row.ResourceVersion is { } version
                ? Option<AggregateVersion>.Some(AggregateVersion.From(version))
                : Option<AggregateVersion>.None);
    }

    /// <summary>The fall-through read's shape: every column a mismatch decision needs.</summary>
    private sealed record StoredBinding(
        Guid? ResourceIdentifier,
        string? Fab,
        string? RequestFingerprint,
        int? ResourceVersion);

    public Task CompleteAsync(
        IdempotencyClaim claim, Guid resourceIdentifier, CancellationToken cancellationToken) =>
        CompleteAsync(claim, resourceIdentifier, Option<AggregateVersion>.None, cancellationToken);

    public Task CompleteAsync(
        IdempotencyClaim claim,
        Guid resourceIdentifier,
        AggregateVersion version,
        CancellationToken cancellationToken)
    {
        Ensure.That(version).IsNotNull();

        return CompleteAsync(claim, resourceIdentifier, Option<AggregateVersion>.Some(version), cancellationToken);
    }

    private async Task CompleteAsync(
        IdempotencyClaim claim,
        Guid resourceIdentifier,
        Option<AggregateVersion> version,
        CancellationToken cancellationToken)
    {
        Ensure.That(claim).IsNotNull();

        var scope = claim.Scope;

        // Spec 454. Typed for the same reason as the fab parameter: an untyped
        // null cannot be inferred. Written in this same fenced UPDATE, so the
        // version can never describe a different answer than the identifier.
        NpgsqlParameter versionParameter = new("resource_version", NpgsqlDbType.Integer)
        {
            Value = version.Match<object>(some: value => value.Value, none: static () => DBNull.Value),
        };

        // Guarded on resource_identifier IS NULL (#2290 phase-6 review), the
        // same guard ReleaseAsync already carries below. Without it, a
        // reservation reclaimed past IdempotencyReclamation.StaleAfter and
        // then completed by the reclaimer could be silently overwritten if
        // the original, merely-slow (not actually dead) attempt finishes
        // afterward and calls this too — the reclaimer's identifier would be
        // replaced by the zombie's, and every future replay would return the
        // wrong resource. With the guard, whichever of the two commits first
        // wins permanently; the loser's write becomes a no-op instead of a
        // silent clobber.
        //
        // #2491. AND reserved_at = {4} is the fence: a takeover (reclaim or
        // sweep-then-reinsert) always changes reserved_at, so a late call from
        // an attempt that has since been overtaken matches no row at all,
        // whether the new holder has merely reserved or already completed.
        // The resource_identifier IS NULL guard above stays — it is now
        // largely redundant, but removing it is a separate refactor.
        const string sql =
            """
            UPDATE idempotency_key
            SET resource_identifier = {3}, completed_at = NOW(), resource_version = {5}
            WHERE key = {0} AND endpoint = {1} AND caller = {2}
              AND resource_identifier IS NULL AND reserved_at = {4};
            """;

        await dbContext.Database.ExecuteSqlRawAsync(
            sql,
            [scope.Key.Value, scope.Endpoint, scope.Caller, resourceIdentifier, claim.ReservedAt, versionParameter],
            cancellationToken);
    }

    public async Task ReleaseAsync(IdempotencyClaim claim, CancellationToken cancellationToken)
    {
        Ensure.That(claim).IsNotNull();

        var scope = claim.Scope;

        // Guarded on resource_identifier IS NULL so a release arriving late
        // cannot delete a reservation that has since completed — which would
        // turn a replayable answer back into a fresh registration.
        //
        // #2491. AND reserved_at = {3} is the same fence as CompleteAsync
        // above: a takeover always changes reserved_at, so a late release
        // from an overtaken attempt matches no row and cannot delete the new
        // holder's live reservation.
        const string sql =
            """
            DELETE FROM idempotency_key
            WHERE key = {0} AND endpoint = {1} AND caller = {2}
              AND resource_identifier IS NULL AND reserved_at = {3};
            """;

        // The outbox leaves its transaction open when a save fails, and a release inside it is rolled back with it.
        if (dbContext.Database.CurrentTransaction is not null)
        {
            await dbContext.Database.RollbackTransactionAsync(cancellationToken);
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            sql, [scope.Key.Value, scope.Endpoint, scope.Caller, claim.ReservedAt], cancellationToken);
    }
}
