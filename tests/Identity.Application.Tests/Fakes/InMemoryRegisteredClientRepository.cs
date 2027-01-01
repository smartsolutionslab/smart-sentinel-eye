using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.Shared.Kernel.Tests;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Identity.Application.Tests.Fakes;

/// <summary>
/// Stands in for <c>RegisteredClientRepository</c> plus
/// <c>AggregateVersionInterceptor</c>. It reproduces the version bump because
/// omitting it left every Application-layer version at 0 — which is also
/// <c>default(int)</c>, so the rotation gate could not be tested at any value
/// that distinguishes a real comparison from no comparison (#1248).
/// </summary>
public sealed class InMemoryRegisteredClientRepository : IRegisteredClientRepository
{
    private readonly List<RegisteredClientAggregate> clients = [];
    private readonly HashSet<Guid> persisted = [];
    private int saveCalls;
    private int getWithinFabCalls;

    public IReadOnlyList<RegisteredClientAggregate> Clients => clients;

    /// <summary>
    /// One-shot: when set, the next <see cref="SaveAsync"/> throws this
    /// instead of committing, then resets to <c>null</c>. Mirrors
    /// <see cref="FakeKeycloakAdminClient.FailNextCall"/>'s shape, for the
    /// same reason — a test injects a Layer-2 loser's exception without a
    /// second real caller racing it.
    /// </summary>
    public Exception? FailNextSaveWith { get; set; }

    /// <summary>
    /// Fires on the <b>second</b> <see cref="SaveAsync"/> call specifically,
    /// independent of <see cref="FailNextSaveWith"/> — the race-path test
    /// needs the create branch's own commit (the first save) to succeed and
    /// only the post-commit disable's save (the second) to throw, simulating
    /// the async <c>WebhookIntegrationRevokedV1</c> disable landing
    /// concurrently and bumping the row's version first. One-shot, same as
    /// <see cref="FailNextSaveWith"/>.
    /// </summary>
    public Exception? FailSecondSaveWith { get; set; }

    /// <summary>
    /// Set once a <see cref="SaveAsync"/> call has thrown via
    /// <see cref="FailNextSaveWith"/> or <see cref="FailSecondSaveWith"/> and
    /// never cleared again by this fake — standing in for EF's own behaviour:
    /// a failed <c>SaveChanges</c> leaves its entity tracked as
    /// <c>Modified</c> with its stale, pre-conflict values, so the identical
    /// failing UPDATE replays on the next <c>SaveChanges</c> against that
    /// same <c>DbContext</c>. <see cref="RepositoryBackedTransactionalCommit"/>
    /// reads this to decide whether its own <c>CommitAsync</c> should re-throw.
    /// </summary>
    public bool HasUnresolvedConcurrencyFailure { get; private set; }

    /// <summary>
    /// One-shot: fires on the <b>second</b> <see cref="GetWithinFabAsync"/>
    /// call specifically, mirroring <see cref="FailSecondSaveWith"/>'s shape.
    /// Disables the matching row in place before the lookup runs, standing in
    /// for the asynchronous <c>WebhookIntegrationRevokedV1</c> handler's own
    /// disable landing between the create branch's commit (whose own
    /// pre-create lookup is the first call) and this race check's inner
    /// lookup (the second) — which then finds nothing, exactly as
    /// production's <c>DisabledAt == null</c> filter would once that handler
    /// has actually run.
    /// </summary>
    public IClock? DisableRowOnSecondGetWithinFab { get; set; }

    /// <summary>
    /// Every call this fake made that the sweep's tests care about the order
    /// of, in order — <c>OrphanedClientSweepTests</c>' U9. Assign the same
    /// list instance to <c>FakeKeycloakAdminClient.CallLog</c> so one
    /// sequence spans both ports the sweep reads from (spec 320 plan §3).
    /// </summary>
    public List<string> CallLog { get; set; } = [];

    /// <summary>
    /// Places a client that already exists in the database, at
    /// <paramref name="version"/>. Distinct from <see cref="Add"/>, which is
    /// the production path for a row being created now: the interceptor does
    /// not bump <c>Added</c> roots, so only a seeded row's next save moves.
    /// </summary>
    public void Seed(RegisteredClientAggregate client, int version = 0)
    {
        Ensure.That(client).IsNotNull();

        AggregateVersions.SetTo(client, version);
        clients.Add(client);
        persisted.Add(client.Id.Value);
        client.ClearPendingEvents();
    }

    public Task<Option<RegisteredClientAggregate>> GetByIdentifierAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken)
    {
        var found = clients.SingleOrDefault(c => c.Id == identifier);
        return Task.FromResult(found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found));
    }

    public Task<Option<RegisteredClientAggregate>> GetByClientIdAsync(
        ClientId clientId, CancellationToken cancellationToken)
    {
        Ensure.That(clientId).IsNotNull();
        // Disabled rows release the name for re-registration (mirrors
        // spec 005's archived-name pattern).
        var found = clients.SingleOrDefault(c =>
            c.ClientId == clientId && c.DisabledAt is null);
        return Task.FromResult(found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found));
    }

    public Task<Option<RegisteredClientAggregate>> GetWithinFabAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken)
    {
        Ensure.That(clientId).IsNotNull();
        Ensure.That(fab).IsNotNull();

        getWithinFabCalls++;
        if (getWithinFabCalls == 2 && DisableRowOnSecondGetWithinFab is { } clock)
        {
            DisableRowOnSecondGetWithinFab = null;
            clients.SingleOrDefault(c => c.ClientId == clientId && c.Fab == fab)?.Disable(clock);
        }

        // Fab is part of the match, not a filter applied afterwards — mirrors
        // the production predicate (spec 180 US1). Disabled rows are excluded,
        // matching GetByClientIdAsync.
        var found = clients.SingleOrDefault(c =>
            c.ClientId == clientId && c.Fab == fab && c.DisabledAt is null);
        return Task.FromResult(found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found));
    }

    public Task<Option<AggregateVersion>> GetVersionAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken)
    {
        var found = clients.SingleOrDefault(c => c.Id == identifier);
        return Task.FromResult(found is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(found.Version));
    }

    public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken)
    {
        var released = clients
            .Where(c => c.ClientId == clientId && c.Fab == fab && c.DisabledAt is not null)
            .MaxBy(c => c.Version.Value);
        return Task.FromResult(released is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(released.Version));
    }

    public void Add(RegisteredClientAggregate client)
    {
        Ensure.That(client).IsNotNull();
        clients.Add(client);
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        saveCalls++;
        if (saveCalls == 2 && FailSecondSaveWith is not null)
        {
            var toThrow = FailSecondSaveWith;
            FailSecondSaveWith = null;
            HasUnresolvedConcurrencyFailure = true;
            throw toThrow;
        }

        if (FailNextSaveWith is not null)
        {
            var toThrow = FailNextSaveWith;
            FailNextSaveWith = null;
            HasUnresolvedConcurrencyFailure = true;
            throw toThrow;
        }

        foreach (var c in clients)
        {
            // Mirrors AggregateVersionInterceptor.RequiresBump: an Added root
            // starts at 0 and is not bumped; an already-persisted root with
            // changes is. Pending events stand in for the change tracker's
            // Modified state — every mutator on this aggregate raises one.
            var wasAlreadyPersisted = !persisted.Add(c.Id.Value);
            if (wasAlreadyPersisted && c.PendingEvents.Count > 0)
            {
                AggregateVersions.Bump(c);
            }

            c.ClearPendingEvents();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Spec 320 plan §3 — mirrors production's <c>DisabledAt == null</c>
    /// filter, matching <see cref="GetByClientIdAsync"/>.
    /// </summary>
    public Task<IReadOnlySet<ClientId>> GetActiveClientIdsAsync(CancellationToken cancellationToken)
    {
        CallLog.Add(nameof(GetActiveClientIdsAsync));

        var active = clients
            .Where(c => c.DisabledAt is null)
            .Select(c => c.ClientId)
            .ToHashSet();
        return Task.FromResult<IReadOnlySet<ClientId>>(active);
    }
}
