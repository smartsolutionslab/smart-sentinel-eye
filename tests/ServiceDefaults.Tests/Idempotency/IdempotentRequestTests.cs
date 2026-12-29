using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.ServiceDefaults.Tests.Idempotency;

/// <summary>
/// ADR-0142's execution rules. The cases that matter are the ones a simpler
/// design gets wrong: a retry arriving while the first attempt is still running,
/// and a failed attempt that must not wedge its key.
/// </summary>
public class IdempotentRequestTests
{
    private static readonly IdempotencyScope Scope =
        IdempotencyScope.For(
            IdempotencyKey.From("key-1"),
            "POST /devices/register",
            "admin@fab",
            Option<string>.Some("munich"),
            IdempotencyFingerprint.Of(new ProbeRequest("fixed")));

    private sealed record ProbeRequest(string Value);

    private static readonly Guid Created = Guid.Parse("0198f1c0-0000-7000-8000-000000000001");

    [Fact]
    public async Task Without_a_key_the_work_runs_and_the_store_is_never_touched()
    {
        RecordingStore store = new();

        var result = await Run(Option<IdempotencyScope>.None, store, TimeProvider.System);

        ShouldBeOk(result, "done");
        store.Begins.ShouldBe(0, "an endpoint without a key must behave exactly as it did before ADR-0142.");
    }

    [Fact]
    public async Task A_first_arrival_does_the_work_and_records_its_identifier()
    {
        RecordingStore store = new();

        var result = await Run(store);

        ShouldBeOk(result, "done");
        store.Completed.ShouldBe(Created);
    }

    [Fact]
    public async Task A_repeat_of_a_completed_key_replays_rather_than_repeating_the_work()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.CompletedWith(Created) };

        var result = await Run(store);

        ShouldBeOk(result, $"replayed {Created}");
        store.WorkRuns.ShouldBe(0, "the whole point is that the operation is applied once.");
    }

    /// <summary>
    /// The case the observed failure was: the retry arrives because the first
    /// attempt is slow, so it lands while that attempt is still running. A store
    /// that only knew "seen or not" would replay nothing here.
    /// </summary>
    [Fact]
    public async Task A_retry_that_arrives_mid_flight_waits_for_the_first_attempt_and_replays_it()
    {
        RecordingStore store = new()
        {
            Next = IdempotencyReservation.InProgress,
            LandsAfter = 3,
        };

        var result = await Run(store, new InstantClock());

        ShouldBeOk(result, $"replayed {Created}");
        store.Begins.ShouldBe(4, "three in-progress reads, then the one that saw it land.");
    }

    [Fact]
    public async Task A_first_attempt_that_never_lands_is_refused_rather_than_waited_on_forever()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.InProgress };

        var result = await Run(store, new InstantClock());

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        problem.ProblemDetails.Title.ShouldBe(IdempotencyHeaders.InProgressErrorCode);
    }

    /// <summary>
    /// Without the release, a request that threw would leave its key reserved
    /// forever — and every retry, which is the thing this mechanism exists to
    /// serve, would be refused for as long as the row survived.
    /// </summary>
    [Fact]
    public async Task A_failed_attempt_releases_its_key_so_a_retry_can_claim_it()
    {
        RecordingStore store = new() { Throws = new InvalidOperationException("Keycloak said no") };

        await Should.ThrowAsync<InvalidOperationException>(() => Run(store));

        store.Released.ShouldBe(1);
        store.Completed.ShouldBeNull();
    }

    /// <summary>
    /// The release must survive the cancellation that usually caused it — the
    /// caller giving up is the ordinary reason this path runs, and a release that
    /// inherited the cancelled token would not run at all.
    /// </summary>
    [Fact]
    public async Task A_cancelled_attempt_still_releases_its_key()
    {
        RecordingStore store = new() { Throws = new OperationCanceledException() };

        await Should.ThrowAsync<OperationCanceledException>(() => Run(store));

        store.Released.ShouldBe(1);
    }

    /// <summary>
    /// #2290 US2. The release runs on the same connection that just failed the
    /// work, so the two failures are correlated and the release's is the less
    /// informative of the pair — the caller needs to know the work failed, not
    /// that the cleanup afterwards also failed. Today the release's exception
    /// escapes instead, because it is thrown with nothing catching it and the
    /// <c>throw;</c> that would surface the work's exception is never reached.
    /// </summary>
    [Fact]
    public async Task A_release_that_throws_does_not_hide_the_failure_that_caused_it()
    {
        RecordingStore store = new()
        {
            Throws = new InvalidOperationException("work failed"),
            ReleaseThrows = new InvalidOperationException("release failed"),
        };

        var escaped =
            await Should.ThrowAsync<InvalidOperationException>(() => Run(store));

        escaped.Message.ShouldBe(
            "work failed", "the work's failure is what the caller needs to see, not the release's.");
    }

    /// <summary>
    /// The activity assertion needs a real listener: <see cref="Activity.Current"/>
    /// is <c>null</c> in a bare xUnit test, so asserting against it without one
    /// would pass whether or not the release failure was ever recorded.
    /// </summary>
    [Fact]
    public async Task A_release_that_throws_records_its_failure_on_the_current_activity()
    {
        using ActivitySource source = new($"{nameof(IdempotentRequestTests)}.{Guid.NewGuid():N}");
        using ActivityListener listener = new()
        {
            ShouldListenTo = activitySource => activitySource == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);

        RecordingStore store = new()
        {
            Throws = new InvalidOperationException("work failed"),
            ReleaseThrows = new InvalidOperationException("release failed"),
        };

        using var activity = source.StartActivity("idempotent-request-test");

        await Should.ThrowAsync<InvalidOperationException>(() => Run(store));

        activity.ShouldNotBeNull("the listener above must have sampled it, or this assertion is vacuous.");
        activity.Events.ShouldContain(
            recorded => recorded.Name == "exception"
                && recorded.Tags.Any(tag => tag.Key == "exception.message" && Equals(tag.Value, "release failed")),
            "the release failure must be recorded on the activity rather than discarded silently.");
    }

    /// <summary>
    /// A refusal is a successful call that created nothing. Completing its key
    /// would make the next retry replay a resource that never existed; releasing
    /// it lets a caller fix the request and retry with the same key.
    /// </summary>
    [Fact]
    public async Task An_operation_that_creates_nothing_releases_its_key_rather_than_completing_it()
    {
        RecordingStore store = new() { CreatesNothing = true };

        var result = await Run(store);

        ShouldBeOk(result, "refused");
        store.Completed.ShouldBeNull();
        store.Released.ShouldBe(1);
    }

    /// <summary>
    /// #2490. A completion failure happens after the work already succeeded, so
    /// the caller must still see that success rather than a 500 for an operation
    /// that in fact went through.
    /// </summary>
    [Fact]
    public async Task A_completion_that_throws_after_the_work_succeeded_still_answers_with_the_work_s_response()
    {
        RecordingStore store = new() { CompleteThrows = new InvalidOperationException("store unavailable") };

        var result = await Run(store);

        ShouldBeOk(result, "done");
    }

    /// <summary>
    /// #2490. Symmetric case for a refusal: the release records that the key is
    /// free again, but its own failure must not turn the refusal response into an
    /// exception.
    /// </summary>
    [Fact]
    public async Task A_release_that_throws_after_a_refusal_still_answers_with_the_refusal()
    {
        RecordingStore store = new() { CreatesNothing = true, ReleaseThrows = new InvalidOperationException("store unavailable") };

        var result = await Run(store);

        ShouldBeOk(result, "refused");
    }

    /// <summary>
    /// #2490 N4. Same listener pattern as
    /// <see cref="A_release_that_throws_records_its_failure_on_the_current_activity"/>:
    /// proves the release-after-refusal path also records its failure via the
    /// shared <c>RecordQuietlyAsync</c> helper, closing a coverage gap left
    /// after the completion path's equivalent fact was added.
    /// </summary>
    [Fact]
    public async Task A_release_that_throws_after_a_refusal_records_its_failure_on_the_current_activity()
    {
        using ActivitySource source = new($"{nameof(IdempotentRequestTests)}.{Guid.NewGuid():N}");
        using ActivityListener listener = new()
        {
            ShouldListenTo = activitySource => activitySource == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);

        RecordingStore store = new()
        {
            CreatesNothing = true,
            ReleaseThrows = new InvalidOperationException("release failed"),
        };

        using var activity = source.StartActivity("idempotent-request-test");

        await Run(store);

        activity.ShouldNotBeNull("the listener above must have sampled it, or this assertion is vacuous.");
        activity.Events.ShouldContain(
            recorded => recorded.Name == "exception"
                && recorded.Tags.Any(tag => tag.Key == "exception.message" && Equals(tag.Value, "release failed")),
            "the release-after-refusal failure must be recorded on the activity rather than discarded silently.");
    }

    /// <summary>
    /// #2490. Same listener pattern as
    /// <see cref="A_release_that_throws_records_its_failure_on_the_current_activity"/>:
    /// a real listener is needed because <see cref="Activity.Current"/> is
    /// <c>null</c> in a bare xUnit test.
    /// </summary>
    [Fact]
    public async Task A_completion_that_throws_records_its_failure_on_the_current_activity()
    {
        using ActivitySource source = new($"{nameof(IdempotentRequestTests)}.{Guid.NewGuid():N}");
        using ActivityListener listener = new()
        {
            ShouldListenTo = activitySource => activitySource == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);

        RecordingStore store = new() { CompleteThrows = new InvalidOperationException("completion failed") };

        using var activity = source.StartActivity("idempotent-request-test");

        await Run(store);

        activity.ShouldNotBeNull("the listener above must have sampled it, or this assertion is vacuous.");
        activity.Events.ShouldContain(
            recorded => recorded.Name == "exception"
                && recorded.Tags.Any(tag => tag.Key == "exception.message" && Equals(tag.Value, "completion failed")),
            "the completion failure must be recorded on the activity rather than discarded silently.");
    }

    /// <summary>
    /// #2490 FR-003. Releasing after a failed completion would let an immediate
    /// retry with the same key re-run the work and create a second resource, so
    /// the failed completion must not be followed by a release.
    /// </summary>
    [Fact]
    public async Task A_completion_that_throws_is_not_followed_by_a_release()
    {
        RecordingStore store = new() { CompleteThrows = new InvalidOperationException("store unavailable") };

        await Run(store);

        store.Released.ShouldBe(0);
    }

    /// <summary>
    /// Spec 302 (#2424/#2492) FR-005 — a claim bound to a different request's
    /// fab or fingerprint must be refused outright: no replay (it is not this
    /// claim's answer to give), and no work (the row belongs to someone
    /// else's request). <see cref="IdempotencyReservation.Mismatched"/> and
    /// <see cref="IdempotencyHeaders.ReusedErrorCode"/> do not exist yet — this
    /// is deliberate, expected compile-error red per the architect's plan; the
    /// engineer's commit is what makes it exist.
    /// </summary>
    [Fact]
    public async Task A_key_bound_to_a_different_request_is_refused_with_422_and_neither_work_nor_replay_runs()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.Mismatched };

        var result = await Run(store);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status422UnprocessableEntity);
        problem.ProblemDetails.Title.ShouldBe(IdempotencyHeaders.ReusedErrorCode);
        store.WorkRuns.ShouldBe(0, "a mismatch must never run the work — the row belongs to a different request.");
        store.Released.ShouldBe(0, "the row is not this claim's to release — it was never claimed.");
        store.Completed.ShouldBeNull();
    }

    /// <summary>
    /// A mismatch must be answered on the very first claim, never waited out
    /// across the in-progress poll loop — an in-flight mismatched row would
    /// otherwise sit through up to five seconds of polling before being
    /// refused.
    /// </summary>
    [Fact]
    public async Task A_mismatched_key_is_refused_without_waiting_out_the_in_progress_poll()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.Mismatched };

        await Run(store, new InstantClock());

        store.Begins.ShouldBe(
            1, "a mismatch must be refused on the very first claim, not polled like an in-progress row.");
    }

    [Fact]
    public async Task An_in_progress_refusal_runs_no_work_and_leaves_the_key_alone()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.InProgress };

        var result = await Run(store, new InstantClock());

        result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe(
            "An earlier request with this Idempotency-Key is still running. Retry shortly.");
        store.Begins.ShouldBe(11, "the first claim and then ten polls.");
        store.WorkRuns.ShouldBe(0);
        store.Released.ShouldBe(0);
        store.Completed.ShouldBeNull();
    }

    [Fact]
    public async Task A_key_reuse_refusal_says_to_send_a_new_key()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.Mismatched };

        var result = await Run(store);

        result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe(
            "This Idempotency-Key was first used for a different request. Send a new key for a new request.");
    }

    [Fact]
    public async Task A_caller_that_gives_up_while_waiting_runs_no_work_and_releases_nothing()
    {
        RecordingStore store = new() { Next = IdempotencyReservation.InProgress };
        using CancellationTokenSource givenUp = new();
        await givenUp.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => IdempotentRequest.ExecuteAsync(
            new IdempotentExecution(Option<IdempotencyScope>.Some(Scope), store, TimeProvider.System),
            store.WorkAsync,
            (identifier, _) => Task.FromResult<IResult>(TypedResults.Ok($"replayed {identifier}")),
            givenUp.Token));

        store.WorkRuns.ShouldBe(0);
        store.Released.ShouldBe(0, "the key belongs to the attempt still running.");
    }

    private static Task<IResult> Run(RecordingStore store) => Run(store, TimeProvider.System);

    private static Task<IResult> Run(RecordingStore store, TimeProvider clock) =>
        Run(Option<IdempotencyScope>.Some(Scope), store, clock);

    private static Task<IResult> Run(
        Option<IdempotencyScope> scope, RecordingStore store, TimeProvider clock) =>
        IdempotentRequest.ExecuteAsync(
            new IdempotentExecution(scope, store, clock),
            store.WorkAsync,
            (identifier, _) => Task.FromResult<IResult>(TypedResults.Ok($"replayed {identifier}")),
            CancellationToken.None);

    /// <summary>
    /// Read off the typed result rather than executed against an
    /// <c>HttpContext</c>. Executing needs a DI container for JSON options and
    /// problem details, which is a lot of scaffolding to assert a string these
    /// tests already know.
    /// </summary>
    private static void ShouldBeOk(IResult result, string expected) =>
        result.ShouldBeOfType<Ok<string>>().Value.ShouldBe(expected);

    /// <summary>Every delay completes at once, so a five-second wait costs nothing.</summary>
    private sealed class InstantClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    private sealed class RecordingStore : IIdempotencyStore
    {
        public int Begins { get; private set; }

        public int Released { get; private set; }

        public int WorkRuns { get; private set; }

        public Guid? Completed { get; private set; }

        public IdempotencyReservation Next { get; set; } =
            IdempotencyReservation.ReservedAs(new IdempotencyClaim(Scope, default));

        public Exception? Throws { get; set; }

        /// <summary>When set, <see cref="ReleaseAsync"/> throws this instead of succeeding (#2290 US2).</summary>
        public Exception? ReleaseThrows { get; set; }

        /// <summary>When set, <see cref="CompleteAsync"/> throws this instead of succeeding (#2490).</summary>
        public Exception? CompleteThrows { get; set; }

        /// <summary>Answer the call successfully, having created nothing.</summary>
        public bool CreatesNothing { get; set; }

        /// <summary>After this many in-progress reads, report the key as landed.</summary>
        public int LandsAfter { get; set; } = int.MaxValue;

        public Task<IdempotentOutcome> WorkAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WorkRuns++;

            if (Throws is not null)
            {
                return Task.FromException<IdempotentOutcome>(Throws);
            }

            return Task.FromResult(
                CreatesNothing
                    ? IdempotentOutcome.NothingCreated(TypedResults.Ok("refused"))
                    : IdempotentOutcome.Created(Created, TypedResults.Ok("done")));
        }

        public Task<IdempotencyReservation> BeginAsync(IdempotencyScope scope, CancellationToken cancellationToken)
        {
            Begins++;

            return Task.FromResult(
                Next.Outcome == IdempotencyOutcome.InProgress && Begins > LandsAfter
                    ? IdempotencyReservation.CompletedWith(Created)
                    : Next);
        }

        public Task CompleteAsync(
            IdempotencyClaim claim,
            Guid resourceIdentifier,
            AggregateVersion version,
            CancellationToken cancellationToken) =>
            CompleteAsync(claim, resourceIdentifier, cancellationToken);

        public Task CompleteAsync(IdempotencyClaim claim, Guid resourceIdentifier, CancellationToken cancellationToken)
        {
            if (CompleteThrows is not null)
            {
                return Task.FromException(CompleteThrows);
            }

            Completed = resourceIdentifier;

            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyClaim claim, CancellationToken cancellationToken)
        {
            Released++;

            return ReleaseThrows is not null ? Task.FromException(ReleaseThrows) : Task.CompletedTask;
        }
    }
}
