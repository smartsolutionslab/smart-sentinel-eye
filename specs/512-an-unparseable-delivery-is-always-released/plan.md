# Implementation Plan: An unparseable MQTT delivery is always recorded, then released

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3300 | **Lane**: autonomous (ADR-0144)

**Revision 2** (2026-12-13), after the adversarial pass (`b9073875`). *Revision 2* at the end lists every delta. The recorder's
behaviour is now stated as four contracts: attempt, retry, lifecycle and concurrency. The engineer implements them as written.

**Revision 3** (2026-12-13), after phase 6 read `dd443845` against MQTTnet 5.2.0's source. Two contracts are added, **release** and
**connection** (FR-014), and steps 1-3 change. *Revision 3* at the end gives a decision for every finding (A-J). Text that revision 3
changed is marked *(rev 3)* where it is easy to miss.

## Summary

`MqttSubscriberHostedService` acknowledges an unparseable delivery only after writing its dead letter, and that rule is right. But the
write can fail permanently, through NUL in `text`, a topic over 256 characters, or a reason over 512 characters or carrying NUL. It can
also fail transiently, and nothing ever retries it. Each failure keeps one broker in-flight slot until the next reconnect, and a
reconnect cannot help a permanent cause.

The fix has two parts:

1. **Make the row storable by construction.** Three value-object factories turn foreign input into column-safe values without losing
   evidence: base64 behind a marker for a body that is not text, a marked cut for an over-long topic, and an escaped, cut reason.
2. **Retry the write in-process, off the dispatch task.** A new `ParseFailureRecorder` tries once inline, exactly as today. On failure it
   retries in the background with the existing backoff until the write lands, then acknowledges. That supplies the redelivery the
   comment at `:139-144` wrongly expected from the broker.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | New factories on three existing `StringValueObject`s. The `DeadLetter` aggregate gains no state. `RawPayload.FromBody(ReadOnlySpan<byte>)` takes a span as a factory parameter, under the "opaque captured payload" exemption. `PrimitiveBoundaryTests` checks model state, and is unaffected. |
| §III boundaries | One context, no `Shared.Contracts` change, no cross-context reference. |
| §IV latency | Leg *Event → overlay state*. No added work for well-formed deliveries, and no head-of-line time on any path (spec header). |
| §VII observability | Five new `[LoggerMessage]`s (ADR-0050; the fifth is revision 3's). The failure, the escalation, the recovery, a release that failed, a delivery left with its ended connection and the shutdown leftovers are all visible. |
| ADR-0049 cancellation | **Two recorded deviations** *(rev 3, finding D)*. Every public async method is meant to take a `CancellationToken` last. `RecordAsync(UnparseableDelivery, IIngestCompletion)` and `StopAsync()` take none, and the frozen tests fix both signatures. **`RecordAsync`**: its only caller is MQTTnet's message handler, whose `MqttApplicationMessageReceivedEventArgs` carries no token. Its first write is deliberately not cancellable by our shutdown: a write that lands must be released on the connection that delivered it, and stopping now waits for exactly that (FR-009). **`StopAsync()`**: what it waits for is bounded without a token. Every retry observes the cancelled stopping token at its next await, so the wait is at most one write already in flight: a retry's write is asked to stop, and a first write runs to Npgsql's timeouts. A host token would not bound the subscriber's stop anyway, because MQTTnet's `DisconnectAsync`, which follows, waits for the dispatch task with no timeout (spec premise 14). The subscriber's `StopAsync(CancellationToken)` used none of its token before this change either. The new `BeginConnectionAsync` **does** take a token, and the subscriber passes `CancellationToken.None` with the reason at the call site. |
| ADR-0096 / ADR-0095 | MQTT 3.1.1, persistent session. FR-014 is how a late release respects it: a packet identifier names a delivery only within the connection that carried it, and the broker resends what was not acknowledged. |
| §VIII trust boundaries | The MQTT body, topic and parser messages are untrusted. This is where they become storable, and nowhere else. |
| ADR-0105 guards | `Ensure.That(value, nameof(value)).IsNotNullOrWhiteSpace()` in both `Truncating` factories. `Ensure.That(...).IsNotNull()` on `RecordAsync`'s arguments. A span cannot be null. |
| ADR-0141 `Option<T>` | Not engaged. The new domain factories take no nullable parameter. `FabIdentifier?` appears only in Infrastructure (the existing `TryParseFab` and the new `UnparseableDelivery` record), where nullable is the house style. |
| ADR-0175 | Unchanged. Nothing is shed: an unrecorded delivery stays unacknowledged, and the broker keeps it. |
| Spec 020 FR-001/004/005/009 | FR-005: release only after recording. FR-006: recovery without intervention. FR-008: the bound is stated and recorded when reached. FR-007: nothing waits on dispatch. |
| ADR-0139 / §Testing | Behaviour-changing, so **red**. |
| ADR-0084 metrics (advisory) | The subscriber is 350 lines today and shrinks, because the capture `try` moves out. The new recorder file stays under 300 (172 after revision 2; revision 3 adds about 50). Its constructor has four parameters. The subscriber's grows from 6 to 7 (it was already over the advisory 4). |
| New ADR needed? | **No** (spec header). |

**Why no schema change for the base64 form.** `raw_payload` reaches people through `GET /events/dead-letters`, and no code parses it.
`DeadLetterDto.RawPayload` is a `string`, `apps/shared` only types it, no UI renders it, and only `UnknownEventType` rows (canonical JSON)
are ever promoted. A marker plus FR-001's third clause makes the stored value injective. A separate encoding column would mean a
migration, a domain property, a DTO field and a route-table change, for a reader that does not exist.

## Where the change lives

### Domain: `src/EventIngestion/Domain/DeadLetter/`

**`RawPayload.cs`**: add `public const string Base64Marker = "base64:";` and

```csharp
public static RawPayload FromBody(ReadOnlySpan<byte> body)
```

- **Text** when `Utf8.IsValid(body)`, `body.IndexOf((byte)0) < 0`, and `!body.StartsWith("base64:"u8)`. The value is
  `Encoding.UTF8.GetString(body)`.
- **Otherwise** the value is `Base64Marker + Convert.ToBase64String(body)`.
- In valid UTF-8 a `0x00` byte only ever encodes U+0000, so the byte test is exact. `Utf8.IsValid` also rejects encoded surrogates.
- `From(string)` is unchanged and stays the EF read converter. Rewrite the class summary's paragraph that says the subscriber "builds this
  from `Encoding.UTF8.GetString(body.Span)`", which becomes false. Keep a short why: PostgreSQL `text` holds neither U+0000 nor invalid
  UTF-8, and the marker keeps the stored value unambiguous.
- *(rev 3, finding J; behaviour-preserving)* There are four tidy-ups:
  - The marker test reads its bytes from `Base64Marker`, not from a second literal `"base64:"u8`. Use a
    `private static readonly byte[]` built once with `Encoding.UTF8.GetBytes(Base64Marker)`. `PrimitiveBoundaryTests` reads only
    public instance properties, so it is unaffected.
  - Move `Base64Marker` above the constructor, as `DeliveryTopic` orders its constants.
  - The summary's first sentence says "captured verbatim", which is now true of text only. Say "verbatim when it is text, and
    base64 behind a marker otherwise".
  - Merge the two empty-body paragraphs, so that "It is also reachable" and "The invariant" again sit next to what they refer to.

  D1-D10 and the domain adversary tests cover this, and they must pass unmodified before and after.

**`DeliveryTopic.cs`**: add `public const string TruncationMarker = "…";` (U+2026) and

```csharp
public static DeliveryTopic Truncating(string value)
```

- Guard: `IsNotNullOrWhiteSpace()`.
- `value.Length <= MaximumLength` gives the value unchanged.
- Otherwise `cut = MaximumLength - TruncationMarker.Length` (255). If `char.IsHighSurrogate(value[cut - 1])`, then `cut--`. The value is
  `value[..cut] + TruncationMarker`.
- Model the summary on `StreamError.Truncating` (`src/StreamDistribution/Domain/Stream/StreamError.cs:37-64`): a separate name because
  shortening a caller's value is right only for foreign input. Say why it carries a marker: a silently cut topic reads as a different,
  real topic.

**`RejectionReason.cs`**: add

```csharp
public static RejectionReason Truncating(string value)
```

- Guard: `IsNotNullOrWhiteSpace()`.
- `text = value.Replace("\0", "\\u0000")`, which writes the six characters `\u0000`.
- Then clip to `MaximumLength` (512), backing off one character when the cut would leave a high surrogate last. No marker, as in
  `Because()` and `StreamError.Truncating`.
- Summary: foreign text such as a parser message that quotes the payload. PostgreSQL text refuses U+0000.

### Infrastructure: `src/EventIngestion/Infrastructure/`

**New `Ingress/ParseFailureRecorder.cs`**:

```csharp
internal sealed record UnparseableDelivery(
    DeliveryTopic Topic,
    FabIdentifier? Fab,
    RawPayload Payload,
    RejectionReason Reason);

internal sealed class ParseFailureRecorder(
    IServiceScopeFactory scopeFactory,
    IngestRetryOptions retry,
    IClock clock,
    ILogger logger) : IDisposable
{
    public Task RecordAsync(UnparseableDelivery delivery, IIngestCompletion completion);
    public Task BeginConnectionAsync(CancellationToken cancellationToken);   // rev 3, FR-014
    public Task StopAsync();
    public void Dispose();
}
```

*(rev 3)* The constructor does not change. Two private fields are new:
- `long generation`: the connection a delivery belongs to. It is read with `Volatile.Read` and advanced with `Interlocked.Increment`.
- `SemaphoreSlim gate = new(1, 1)`: the release gate.

See *Release contract* and *Connection contract*.

How it behaves:

0. **One attempt (FR-006).** A single private method performs an attempt, and both the inline path and the retry call it, so the
   two cannot drift. It does three things:
   - `await using` a **new** `AsyncServiceScope` from `scopeFactory`, resolve `IDeadLetterRepository` from it, and
     `Add(DeadLetter.Capture(topic, fab, payload, reason, DeadLetterReason.ParseFailure, null, clock))`.
   - `await SaveAsync(token)`.
   - Dispose the scope when the attempt ends, whether it succeeded or failed.

   Nothing from an attempt outlives it: no scope, `DbContext`, repository or `DeadLetter` is kept for the next one. EF keeps a failed
   `SaveChanges`' added entities tracked, so a reused context inserts every earlier attempt's row on the first success. The adversary's
   `Every_attempt_has_its_own_unit_of_work_so_a_landed_retry_never_carries_an_earlier_attempts_row` pins this, through `Opened ==
   Disposed` and one saved row. The caller's `try` covers the **whole** attempt, not only `SaveAsync`: opening the scope, resolving and
   adding can throw too (`A_failure_while_building_the_write_rather_than_saving_it_is_retried_and_never_escapes`).
1. **Inline attempt.** *(rev 3)* `RecordAsync` checks its guards, reads `captured = Volatile.Read(ref generation)`, and returns
   its work **tracked** in the pending set exactly as a retry is (*Concurrency contract*), so `StopAsync` waits for it (FR-009).
   The guards still throw before anything is tracked or written
   (`Recording_without_a_delivery_or_a_completion_is_refused_before_any_write`). The work is one attempt with
   `CancellationToken.None`:
   - **On success**, `await ReleaseAsync(completion, topic, captured)` (*Release contract*) and return. Revision 2 left this release
     unguarded and said "MQTTnet logs it". That was false: `new MqttClientFactory()` builds the client with `MqttNetNullLogger`, and
     `ProcessReceivedPublishPackets` drops `ObjectDisposedException` and `OperationCanceledException` without a word (finding C). The
     write is still **not** repeated (`A_release_that_throws_never_causes_the_dead_letter_to_be_written_again`). The inline path
     never logs `ParseFailureRecordedAfterRetry`.
   - **On any exception**, including a token-less OCE, log the existing `DeadLetterCaptureFailed(ex, topic, ex.Message)`, start the
     tracked retry with `captured`, and return without awaiting it (FR-007).
2. **Tracked retry.** It runs on the recorder's stopping token (see *Lifecycle contract* for which copy) and carries the `captured`
   generation of its delivery. Its state is held in **locals of that retry**: `backoff = InitialBackoff`, `since = clock.UtcNow`,
   `attempts = 1` and `escalated = false`. Never hold them in recorder fields: escalation is once per delivery, not once per
   recorder.
   - *(rev 3, finding G)* **The first statement is `await Task.Yield();`.** Without it, the retry runs synchronously on the caller,
     MQTTnet's dispatch task, until its first await that does not complete synchronously. With a zero `InitialBackoff` and an attempt
     that fails without yielding, that is never, and dispatch spins for every fab (FR-007). The yield makes FR-007 hold by
     construction, whatever the options say.

   Then loop:
   - `await Task.Delay(backoff, token)`. *(rev 3)* Then, if `Volatile.Read(ref generation) != captured`, log
     `ParseFailureConnectionEnded(topic)` and end: the connection that delivered this is gone (FR-014). Otherwise make one attempt
     with `token`. The delay comes first, so a retry that begins after stopping has started ends before it writes, and the
     generation check comes after it, so a retry ends before writing again on a connection that is no longer its own.
   - **Success**: the write has landed, **whatever the token says by now**. Do not consult the token. Log
     `ParseFailureRecordedAfterRetry(topic, attempts)`, then `await ReleaseAsync(completion, topic, captured)`. The task ends. This
     is FR-009's landed case, pinned by `A_retry_write_that_lands_while_stopping_is_released_once_and_before_stopping_returns`. A write
     that ignored cancellation and landed during stop is acknowledged before `StopAsync` returns, because `StopAsync` waits for this
     task. *(rev 3, finding J)* The log line stays **before** the release, and its text drops "; its delivery is released": it reports
     the write, which has happened, and a failed or skipped release reports itself. Moving the line after the acknowledgement would
     make the frozen U2, which reads the log the moment it sees the release, race its own poll.
   - **`OperationCanceledException` while the token is cancelled** (#3299's rule, from either the delay or the write): log
     `ParseFailureUnrecordedAtShutdown(topic)`. The task ends with no acknowledgement. Stopping wins over a moved generation, because
     the delay's cancellation is seen first.
   - **Any other exception**, including an OCE raised while the token is not cancelled: if not yet escalated and
     `clock.UtcNow - since >= MaximumRetryWindow`, log `ParseFailureStillUnrecorded(ex, topic, elapsed)` once, with this latest
     exception. Then `backoff = min(backoff × 2, MaximumBackoff)`, the same doubling as `PersistenceLoopHostedService.NoteProgress`.
3. **`StopAsync`**: cancel the source with `CancelAsync` if it is not already cancelled. *(rev 3)* Then wait until **nothing in the
   pending set is still running**. Take the set's keys, keep those with `!IsCompleted`, and await them. Repeat until none remain,
   because a first attempt that fails while stopping waits starts a retry after the snapshot was taken. Filter on `IsCompleted` rather
   than on emptiness: a finished task can still be in the set until its removal continuation runs, and waiting for emptiness would
   spin. The loop ends: after the cancel, every new retry ends at its first delay without I/O, and only a first attempt already
   running can still be writing. It never throws, because every exit inside an attempt and a retry is caught. A `RecordAsync` that
   arrives after stop still makes its inline attempt, and a retry it starts ends at its first delay.
4. **`Dispose`**: cancel the source if it is not already cancelled, then dispose it. It does **not** wait (FR-013). *(rev 3)* It does
   **not** dispose `gate`: a retry whose write lands after `Dispose` still takes the gate to decide its release, and a disposed
   `SemaphoreSlim` would fault that retry's task, which nobody awaits. A `SemaphoreSlim` owns nothing unmanaged unless its
   `AvailableWaitHandle` is read, and this code never reads it. CA2213 is not enabled under `AnalysisMode=Recommended`. If the Release
   build reports the undisposed gate anyway, **stop and report it to the architect**: do not suppress the warning (ADR-0144), and do
   not dispose the gate.

**Release contract** *(rev 3, findings A and C)*. There is one private `ReleaseAsync(completion, topic, captured)`, and both
attempt kinds use it:

1. `await gate.WaitAsync(CancellationToken.None)`, then `try`/`finally { gate.Release(); }` around the rest.
2. If `Volatile.Read(ref generation) != captured`: log `ParseFailureConnectionEnded(topic)` and return without acknowledging.
3. Otherwise `try { await completion.AbandonedAsync(CancellationToken.None); } catch (Exception ex) { logger.ParseFailureReleaseFailed(ex, topic); }`.
   That is a logged catch at the boundary to a foreign library, not a swallow. Nothing is retried.

The gate is held across the acknowledgement on purpose. `BeginConnectionAsync` takes the same gate, so a PUBACK is always sent, or
fails, before MQTTnet creates the next connection, and a release that starts after the boundary sees the moved generation. That is
also `IMqttClient`'s documented rule that `ConnectAsync` must not run concurrently with sends. A release only ever waits behind
another release or a boundary, and both are brief. A PUBACK sent after `Cleanup` meets a null adapter and throws at once (`Send`
dereferences `_adapter`), so it never waits on a dead socket.

**Connection contract** *(rev 3, finding A, FR-014)*. `BeginConnectionAsync(cancellationToken)`:
`await gate.WaitAsync(cancellationToken)`, then `try { Interlocked.Increment(ref generation); } finally { gate.Release(); }`. That is
all. It never touches `stopping`, it never cancels anything, and it never waits for retries to end. An old retry ends at its next
wake, at most one `MaximumBackoff` later, and its release, if its write landed, finds the moved generation. Why each piece is
needed, by MQTTnet v5.2.0's source (spec premise 13):

- **Why a boundary at all.** `AcknowledgeAsync` sends on the client's *current* adapter, and the subscriber keeps one client across
  reconnects. So a release that outlives its connection names a packet identifier on a connection that never carried it.
- **Why `ConnectingAsync`.** `ConnectAsync` awaits its `ConnectingAsync` handlers before `Cleanup()` and before it assigns the new
  `_adapter`. Holding the gate there therefore orders every release strictly before or strictly after the new connection exists.
  `DisconnectedAsync` would not do: MQTTnet raises it fire-and-forget (`Task.Run(...).RunInBackground`), and a stale one from a refused
  CONNECT can arrive while a later connection is up. `MqttConnectionLoop.DropSignal` documents exactly that.
- **Why capturing at `RecordAsync` is correct.** The handler runs on the dispatch task of the connection that delivered it.
  `DisconnectCore` awaits that task before `Cleanup`, and `ConnectAsync` starts only from `Disconnected`. So no `ConnectingAsync` can
  run while a handler is still in `RecordAsync`'s synchronous prologue.
- **Why a number, not a token.** A token per connection needs a source per connection, a linked source per retry, and disposal rules
  that survive `Dispose` (revision 2's lifecycle lesson, three times over). A number checked after each delay and under the gate gives
  the same guarantee. It costs only that an old retry ends up to one `MaximumBackoff` late, and that a write already in flight at the
  boundary is not interrupted. If that write lands, it is recorded and not released, and the broker's resend records it a second time
  (spec A5).
- **What is deliberately given up.** If the broker *lost* the session (no resend), a retry ended at the boundary leaves no dead
  letter. The delivery itself was already lost at the broker for every path, so only the evidence of one unparseable message goes with
  it. Writing on without releasing would keep that evidence. It would also record every retry pending at an ordinary reconnect twice,
  and let retries pile up across reconnects again (revision 2's (*k* + 1) × 2000). Rejected.

**Lifecycle contract (FR-013).** `StopAsync` and `Dispose` are lifecycle calls. The host makes them one after the other and never
concurrently with each other, but either may run while `RecordAsync` runs on MQTTnet's dispatch task.

- **Both cancel before anything is disposed.** Each cancels the source only if `IsCancellationRequested` is still false, and that
  property stays readable after `Dispose`. `Dispose` always cancels before disposing, so a disposed source is always a cancelled one.
  Calling either one twice, or `StopAsync` after `Dispose`, is therefore safe. `CancelAsync` and `Cancel` on a disposed source would
  throw `ObjectDisposedException`, and the check avoids that.
- **Nothing reads `CancellationTokenSource.Token` after construction.** It throws `ObjectDisposedException` once the source is
  disposed. Copy the token into a readonly field in the constructor, and have every retry use that copy. An explicit constructor
  replacing the primary one is fine, because the parameter list does not change. A copied `CancellationToken` stays readable after
  its source is disposed, and because `Dispose` cancels first, it reports cancelled. So a delivery recorded after `Dispose` makes
  its inline attempt, and its retry ends at the first delay, logged at Warning, without an `ObjectDisposedException` faulting a task
  nobody awaits.
- **Without the cancel in `Dispose`, a pending retry never ends.** A retry holding a token from a source that was disposed without
  being cancelled keeps retrying for the life of the process. The subscriber's `Dispose` is documented as the safety net for a host
  that disposes without a clean `StopAsync`, so this path is real.

**Concurrency contract.** Three sides touch the pending set at once. `RecordAsync` adds a retry on MQTTnet's dispatch task, each
retry removes itself on a thread-pool continuation, and `StopAsync` takes a snapshot on the host's thread. So the set **MUST** be a
`ConcurrentDictionary<Task, byte>`, keyed by the retry's task. A `List<Task>` or `HashSet<Task>` is not acceptable, and neither is any
collection without a lock.

- **Add, then attach the removal.** Add the task first, then attach the removal as
  `task.ContinueWith(ended => pending.TryRemove(ended, out _), TaskScheduler.Default)`. That order means a retry that has already
  finished is still removed, and is never removed before it was added.
- **`StopAsync` awaits a copy.** It awaits `pending.Keys`, which is a copy, so a retry that ends while it waits does not mutate what
  it is iterating.
- **This is a requirement because no test enforces it.** The adversary's mutant R21, a plain `List`, survives every test: the race
  is real but rare, and no test reaches it reliably. Phase 6 checks this paragraph by reading.
- *(rev 3)* **`RecordAsync`'s own work is tracked the same way**: add, then attach the removal. One private helper serves both, so the
  two cannot drift. The pending set now holds first attempts and retries alike, and the name of the set does not need to change.

**Class summary** *(rev 3, finding E)*. Revision 2's summary says the dispatch task "is never held". Correct it: dispatch is held for
the first attempt, as before this change, and never for a retry. The decision to keep the inline attempt is in spec *Out of scope*.

Logging uses the **subscriber's** logger, which is passed in, so the log category of the moved lines does not change. The topic logged is
the stored, possibly cut, one: it is what an operator will find in the table.

**`Ingress/MqttSubscriberHostedService.cs`**:

- Constructor: add `IOptions<IngestRetryOptions> retry`. It is already registered in `AddIngestTelemetryAndOptions`, so DI resolves it
  and no registration changes.
- Field: `private readonly ParseFailureRecorder parseFailures = new(scopeFactory, retry.Value, clock, logger);`
- `OnMessageReceived`'s parse-failure branch becomes one call,
  `await CaptureDeadLetterAsync(topic, body, result.Error ?? "unknown parse failure", new MqttDeliveryCompletion(args));`
  followed by `return;`. The conditional `AcknowledgeAsync` goes; the recorder acknowledges.
- New, beside `TryParseEnvelope` and for the same reason (a pure seam a unit test can drive):

  ```csharp
  internal static UnparseableDelivery ToUnparseableDelivery(string topic, ReadOnlyMemory<byte> body, string error)
  ```

  It returns `new UnparseableDelivery(DeliveryTopic.Truncating(topic), TryParseFab(topic), RawPayload.FromBody(body.Span),
  RejectionReason.Truncating(error))`. It is pure, with no logging and no counter. It is the **only** place the four stored values
  are derived, so FR-004's fab-from-the-full-topic rule has exactly one site, and S1 tests that site.
- `CaptureDeadLetterAsync(topic, body, error, completion)` does four things, in this order:
  - logs `RejectingMqttDelivery(topic, error)` with the handler's full topic, as today;
  - builds `var delivery = ToUnparseableDelivery(topic, body, error);`;
  - if `delivery.Fab is null`, logs `UnattributableDeadLetter(topic, Interlocked.Increment(ref unattributableDeadLetters))`, which
    is the same full topic and the same counter as today, and does not parse the fab a second time;
  - returns `parseFailures.RecordAsync(delivery, completion)`.

  Every value is built before the handler returns, so no retry ever touches `args.ApplicationMessage`.
- `StopAsync`: `await parseFailures.StopAsync()` goes after `await loop` and before `TryDisconnectAsync`. That way no acknowledgement
  races a disposed client, and a retry write that lands during stop can still send its acknowledgement (FR-009). `Dispose` calls
  `parseFailures.Dispose()` **first**, so pending retries are told to end before the client they would acknowledge on is disposed.
  *(rev 3)* The order is now load-bearing for the first attempt too: W2 pins that its PUBACK goes out before DISCONNECT.
- *(rev 3, FR-014)* **Connection boundary.** In `StartAsync`, attach `connection.Client.ConnectingAsync += OnConnecting;` next to
  the message handler, **before** the loop is started, so the first connect already passes through it. The handler is
  `private Task OnConnecting(MqttClientConnectingEventArgs args) => parseFailures.BeginConnectionAsync(CancellationToken.None);`.
  Give it a one-line why at the call site: a new connection must not begin while a release is still choosing its connection, and the
  event carries no token. In `StopAsync`, detach it **after** `await loop`, never before. A reconnect the loop is still making while
  stopping must still pass the boundary, or a retry that lands during stop could acknowledge on it. `MqttConnectionLoop` is not
  touched.
- *(rev 3, finding J)* Leave `StopAsync`'s clearing of `connection`, `loop` and `loopCancellation` as it is, with no comment. It
  serves `Dispose`'s safety net, as `Dispose`'s summary already says, and the generic host never restarts a hosted service. The
  recorder's one-way stop is therefore never reached by a second `StartAsync`.
- Comments: rewrite `:135-144` and the removed catch's comment (`:340-343`) to the true why, in one or two lines. A delivery that cannot
  be parsed is recorded, then released, and never released unrecorded. The recorder retries the write itself because mosquitto resends
  an unacknowledged delivery only on reconnect. No spec or issue numbers go in the source.

**`Log.cs`**: five new `[LoggerMessage]` methods (texts are fixed; tests match the quoted phrases):

| Method | Level | Message |
|---|---|---|
| `ParseFailureStillUnrecorded(this ILogger, Exception, string topic, TimeSpan elapsed)` | Error | "Dead letter for topic '{Topic}' is still not recorded after {Elapsed}; its delivery stays unacknowledged and holds an in-flight slot while the write is retried." |
| `ParseFailureRecordedAfterRetry(this ILogger, string topic, int attempts)` | Information | *(rev 3)* "Dead letter for topic '{Topic}' recorded after {Attempts} attempts." |
| `ParseFailureUnrecordedAtShutdown(this ILogger, string topic)` | Warning | "Dead letter for topic '{Topic}' was still not recorded at shutdown; its delivery stays with the broker for the next connection." |
| `ParseFailureReleaseFailed(this ILogger, Exception, string topic)` | Warning | "Dead letter for topic '{Topic}' is recorded but releasing its delivery failed; the broker will redeliver it." |
| `ParseFailureConnectionEnded(this ILogger, string topic)` *(rev 3)* | Warning | "Dead letter for topic '{Topic}' was not released before its connection ended; the broker resends the delivery on the next connection." |

`ParseFailureConnectionEnded` is used in two cases: a retry that ends at its wake because its generation moved, and a landed write
whose release finds the generation moved. Its text is true of both, because in both the delivery was not released and the broker
resends it. Tests match `was not released before its connection ended`.

`DeadLetterCaptureFailed` keeps its text and level.

### Why the retry has no give-up point (FR-008)

A time bound needs an exit, and every available exit is worse than continuing:

- **Acknowledge unrecorded.** This discards the payload with one log line. That is spec 020's original defect, and
  `IIngestCompletion.AbandonedAsync`'s contract forbids it.
- **Stop retrying, stay unacknowledged.** That is the issue itself: a slot lost until the next reconnect.
- **Stop the host, or force a reconnect.** After FR-001-003 the row is storable by construction, so a write that keeps failing means the
  database is unwritable. Restarting during an outage takes down every fab's ingestion, HTTP included, to retry the same write in the
  next process. The subscriber's own catch (`:340-341`) already rejects "a database outage must not bring the subscriber down".

The persistence loop already makes this choice for its own dead letters: `RecordRejectionAsync` failing puts the delivery back on
`carried` indefinitely (`PersistenceLoopHostedService.cs:252-260, 322-326`). `MaximumRetryWindow` keeps its meaning, "how long before we
stop hoping", but here what is reached is an Error line, because there is nowhere further to send the delivery. Retries are bounded in
**rate** by `MaximumBackoff`. They are bounded in **number per connection** by the broker's in-flight window: a pending retry holds
its delivery's slot, so one connection can never have more pending retries than slots. Revision 1 said this bound held outright, and
revision 2 found that it did not hold across reconnects: (*k* + 1) × 2000 over *k* reconnects. *(rev 3)* It holds again. FR-014 ends
every retry of an ended connection at its next wake, so old retries overlap the new connection's for at most one `MaximumBackoff`,
and the bound is one window, two for that moment.

### Rejected alternatives

- **Retry inside the MQTTnet handler.** Dispatch is sequential (premise 11), so every fab's deliveries would wait behind a parse failure
  (spec 020 FR-009). A cause nobody has named yet would then stall ingestion entirely instead of costing one slot.
- **Hand parse failures to the persistence loop.** `IngestDelivery` requires an `EventEnvelope`, and the loop is keyed on
  `EventIdentifier`. Carrying an unparsed delivery would mean reshaping the channel contract for a side path.
- **Escape NUL instead of base64.** That is ambiguous against a payload that already contains the text `\u0000`, and it still mangles
  invalid UTF-8.
- **A reversible escape for the reason (escape `\` as well).** Rejected deliberately (spec FR-003). The reason is read by people and
  never decoded, so reversibility buys nothing. Escaping every backslash would rewrite each path and escape a parser message quotes.
  The adversary pins the chosen form with `A_reason_without_a_nul_is_kept_character_for_character`, whose rows include a reason
  that already contains the text `\u0000`.
- **Release the retained body early, to bound memory.** Not possible here. The acknowledgement needs MQTTnet's event args, and they
  keep the application message alive (*Risks*).
- **Register the recorder in DI.** It would change `EventIngestionRegistrationCharacterisationTests` and the log category, and the
  subscriber is its only user. The subscriber already constructs its collaborators with `new` (`MqttConnectionLoop`, `MqttBackoff`).
- *(rev 3)* **End retries on `DisconnectedAsync`.** MQTTnet raises it fire-and-forget after the fact, and a stale one from a refused
  CONNECT can arrive while a later connection is up. It does not order anything. `ConnectingAsync` does (*Connection contract*).
- *(rev 3)* **Keep writing after the boundary, and only stop releasing.** That would keep the evidence when the broker lost the
  session. It would also record every retry pending at an ordinary reconnect twice, and let retries and their retained bodies pile up
  across reconnects again (*Connection contract*, last bullet).
- *(rev 3)* **A cancellation source per connection.** It is rejected in favour of a number (*Connection contract*).
- *(rev 3, finding E)* **A short timeout on the first attempt.** It would cancel commits that may still land, which is a duplicate
  row, and during an unreachable-database outage the deliveries held behind the write could not be stored anyway.
- *(rev 3, finding F)* **One dead-letter identifier per delivery across attempts.** It would absorb only a retried commit that had
  landed, and only if SQLSTATE 23505 on the primary key were classified as "already recorded". The other duplicate sources (spec A5)
  are resent deliveries, which a per-delivery identifier cannot match. Accepted with #3349's class.
- *(rev 3, finding H)* **Fix `Because()` here.** It is a different path, in a file this PR does not touch, and by reading it is
  latent. It is a follow-up issue (spec *Out of scope*).

## Tests

All new-behaviour tests are red against a declarations-only commit, where the declared members exist and throw
`NotImplementedException`. For D, U and I that commit is **T001**, where the three factories and the recorder are declared and the
subscriber is untouched. For S it is **T016**, which adds only the stub `ToUnparseableDelivery` that nothing calls. *(rev 3)* For V
and W it is **T018**, which adds only the stub `BeginConnectionAsync` on top of the revision-2 fix. A compile error is not the red. Expected values are written into the tests as literals, not read from the new constants.

### Domain: new `tests/EventIngestion.Domain.Tests/DeadLetter/StorableDeadLetterValueObjectTests.cs`

| # | Test (ADR-0053) | Input → expected |
|---|---|---|
| D1 | `A_body_that_is_utf8_text_without_nul_is_captured_verbatim` (theory) | `"{not json"`, `""`, `"  padded  "`, `"héllo ✓"` (as UTF-8) → identical text |
| D2 | `A_body_containing_a_nul_byte_is_captured_as_base64_behind_the_marker` | `08 00 12 05` → `"base64:CAASBQ=="`; the suffix decodes back to the bytes |
| D3 | `A_body_that_is_not_valid_utf8_is_captured_as_base64_rather_than_replaced` | `C3 28` → `"base64:wyg="` |
| D4 | `A_nul_as_the_last_byte_still_makes_the_body_base64` | `"abc\0"` → `"base64:YWJjAA=="` |
| D5 | `A_text_body_that_starts_with_the_marker_is_encoded_so_the_marker_is_never_ambiguous` | `"base64:abc"` → `"base64:YmFzZTY0OmFiYw=="` |
| D6 | `A_topic_within_the_column_is_kept_exactly` | 256 characters → identical |
| D7 | `A_topic_longer_than_the_column_is_cut_to_fit_and_marked` | `"fab/hamburg/plc/" + 300 × 'd'` → length 256, the first 255 characters, then `…` |
| D8 | `A_topic_cut_never_splits_a_surrogate_pair` | a topic over 256 with a surrogate pair at indices 254-255 → no lone surrogate, length ≤ 256, ends with `…` |
| D9 | `A_nul_in_a_reason_is_written_as_an_escape` | `"a\0b"` → `"a\\u0000b"` |
| D10 | `A_reason_longer_than_the_column_is_cut_to_fit_without_splitting_a_surrogate_pair` (theory) | 600 × `x` → 512, a prefix; a pair at 511-512 → length 511, no lone surrogate |

### Infrastructure: new `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderTests.cs`

The fakes are hand-written and nested private, mirroring `PersistenceLoopHostedServiceTests` (ADR-0054). They are:

- `ScriptedDeadLetterRepository : IDeadLetterRepository`, a singleton across scopes. It has a `Script` of per-attempt outcomes
  (an exception to throw, or success; after the script ends, `FailAlways` decides). It records `Added`, `Saved`, and an `Attempts` count
  read with `Interlocked`/`Volatile`. It honours its cancellation token.
- `RecordingCompletion : IIngestCompletion`, which counts `Abandoned` (Interlocked) and has an optional `ThrowOnAbandoned`. Its
  `StoredAsync` is a no-op with no counter: nothing on this path stores, and S1144 flags a private member nobody reads. That is the
  test-writer's rename, and it is right.
- An `AdvancingClock` copy.
- A logger that records entries.

Options are `InitialBackoff` 5 ms, `MaximumBackoff` 20 ms and `MaximumRetryWindow` 100 ms unless a test says otherwise. Waits poll every
10 ms against a 5 s deadline (ADR-0150). A failing write throws a test-local `TransientDatabaseException : DbException`, unless a test
says otherwise. Revision 1 called it `TransientDatabaseFailure`, but S3376 wants an exception's name to end in `Exception`. The
test-writer's rename is right, and nothing in this plan depends on the old name.

| # | Test | Setup → assertion |
|---|---|---|
| U1 | `A_dead_letter_written_at_the_first_attempt_releases_its_delivery_before_recording_returns` | Script: success. After `await RecordAsync`: one saved letter, whose topic, fab, payload and reason are the inputs, with `Reason == ParseFailure` and `Kind` null; `Abandoned == 1`. |
| U2 | `A_dead_letter_whose_first_write_fails_is_retried_in_process_and_its_delivery_released_once_it_lands` | Script: fail, fail, success. Right after `RecordAsync`, `Abandoned == 0`. Wait for `Abandoned == 1`. Then `Attempts == 3`, one saved letter, one Error containing "Failed to capture dead letter", and one Information containing "recorded after 3 attempts". |
| U3 | `Recording_returns_while_the_write_is_still_failing_so_the_next_delivery_is_not_held_behind_it` | `FailAlways`. `RecordAsync(...).WaitAsync(1 s)` completes. Then wait for `Attempts >= 3`. |
| U4 | `A_delivery_is_never_released_while_its_dead_letter_is_unwritten` | `FailAlways`. Wait for `Attempts >= 5`. `Abandoned == 0`. |
| U5 | `A_failing_write_is_retried_at_the_backoff_rate_not_in_a_tight_loop` | Both backoffs 50 ms, `FailAlways`. A Stopwatch runs from `RecordAsync`. Wait for `Attempts >= 3`; elapsed ≥ 100 ms. A lower bound only, never an upper. |
| U6 | `Stopping_ends_the_retries_and_leaves_the_delivery_with_the_broker` | `FailAlways`. Wait for `Attempts >= 2`. `StopAsync().WaitAsync(5 s)`, then take a snapshot. After 5 × `MaximumBackoff`, `Attempts` equals the snapshot, `Abandoned == 0`, and there is one Warning containing "still not recorded at shutdown". |
| U7 | `A_dead_letter_still_unwritten_after_the_retry_window_is_reported_once_at_error` | Window 50 ms, `FailAlways`. Wait for an Error containing "is still not recorded after", then for 5 more attempts. Exactly one such entry. |
| U8 | `Every_attempt_writes_a_fresh_dead_letter` | Script: fail, success. Wait for `Abandoned == 1`. `Added.Count == 2` with distinct `Id`s, and `Saved[0].Id == Added[1].Id`. |
| U9 | `A_release_that_fails_after_a_retried_write_is_logged_and_does_not_fault_stopping` | Script: fail, success. `ThrowOnAbandoned`. Wait for the release to be attempted. `StopAsync` does not throw, and there is one Warning containing "releasing its delivery failed". |
| U10 | `A_cancellation_that_is_not_ours_is_retried_like_any_other_failure` | Script: `new OperationCanceledException()` (token-less), then success. Wait for `Abandoned == 1`. |
| U11 | `Disposing_without_stopping_ends_every_pending_retry_and_releases_nothing` (revision 2, T017) | `FailAlways`. Wait for `Attempts >= 2`. Call `Recorder.Dispose()` and **not** `StopAsync`. Wait for one Warning containing "still not recorded at shutdown", then take a snapshot of `Attempts`. After 10 × `MaximumBackoff`: `Attempts` equals the snapshot, `Abandoned == 0`, and exactly one such Warning. The harness's own `Dispose` then calls `StopAsync` after `Dispose`, which must not throw (FR-013). |
| U12 | `A_delivery_recorded_after_disposal_gets_its_inline_attempt_and_no_retry` (revision 2, T017) | `FailAlways`. `Recorder.Dispose()`. `RecordAsync(...).WaitAsync(1 s)` completes without throwing. Wait for one Warning containing "still not recorded at shutdown". After 10 × `MaximumBackoff`: `Attempts == 1` and `Abandoned == 0`. |

U11 is red under a `Dispose` that only disposes. The retries keep their live token, keep writing, and never log the Warning. U12 is
red under a retry that reads `stopping.Token`: the `ObjectDisposedException` faults a task nobody awaits, and no Warning ever appears.

### Infrastructure: new `tests/EventIngestion.Infrastructure.Tests/UnparseableDeliveryTests.cs` (revision 2, T017)

These drive `MqttSubscriberHostedService.ToUnparseableDelivery` directly, as `MqttEnvelopeParsingTests` drives `TryParseEnvelope`. The
file is new because `MqttEnvelopeParsingTests` is a guard that stays unmodified.

| # | Test | Input → expected |
|---|---|---|
| S1 | `A_delivery_whose_topic_is_cut_before_its_device_segment_is_still_attributed_to_the_fab_its_full_topic_names` | Topic `"fab/hamburg/" + 300 × 's' + "/dev-1"`, body `{not json`, error `envelope parse failed: x`. **First** assert that `Topic.Value.Split('/').Length` is 3, with the message "the cut must remove a separator, or this test cannot tell the full topic from the cut one". Then `Topic.Value` is `topic[..255] + "…"` and `Fab` is `FabIdentifier.From("hamburg")`. |
| S2 | `An_unparseable_delivery_carries_the_storable_forms_of_its_body_and_reason` | Topic `fab/hamburg/plc/dev-1`, body `08 00 12 05`, error `"envelope parse failed: a\0b"`. Expect `Topic.Value` to be the topic, `Fab` to be hamburg, `Payload.Value` to be `"base64:CAASBQ=="` and `Reason.Value` to be `"envelope parse failed: a\\u0000b"`. |

S1 is the only test that discriminates FR-004 (spec FR-004 says why I2 cannot). S2 pins at unit level the wiring that I1 and I3 pin
only when a stack runs.

### Infrastructure: new `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderReleaseTests.cs` (revision 3, T019)

This is a new file because U1-U12 and the adversary's file are frozen. **Copy** the adversary's fakes into it as nested private
classes, and do not share them (ADR-0054, T008's rule):
- `Ledger` with `OnSave`, `Attempts`, `Saved` and its per-scope `UnitOfWork`;
- `CapturingLogger`;
- `AdvancingClock`;
- `TransientDatabaseException`.

The one new fake is a `RecordingCompletion` whose `AbandonedAsync` counts with `Interlocked`, then runs an optional
`Func<Task> OnAbandoned` (to block or to throw). Options, `Deadline` (5 s), `Prompt` (2 s) and `Settle` (200 ms) are as in the
adversary's file. Every wait is a polled condition (ADR-0150). A save that "holds" sets an `entered` TCS, then awaits a `release` TCS
**without** observing its token, as a commit already on the wire does (the adversary's `HoldAsync`). Each test that holds a save or
a release sets its TCS in a `finally` that covers everything after the hold is observed, so a failing assertion never leaves a task
hanging for the harness's `StopAsync`. "The Warning" below means an entry at `LogLevel.Warning` whose message contains both the quoted
phrase and `'fab/hamburg/plc/dev-1'`.

| # | Test | Setup → assertion | Red on T018 because |
|---|---|---|---|
| V1 | `A_retry_pending_when_a_new_connection_begins_ends_without_releasing_its_delivery` | Every save fails. `RecordAsync`, then wait for `Attempts >= 2`. `await BeginConnectionAsync(CancellationToken.None).WaitAsync(Prompt)`. Wait for the Warning "was not released before its connection ended", **then** take a snapshot of `Attempts` (a retry past its check may make one last attempt). After `Settle`: `Attempts` equals the snapshot, `Abandoned == 0`, exactly one such Warning, and no Warning containing "still not recorded at shutdown". | `BeginConnectionAsync` throws `NotImplementedException` |
| V2 | `A_retry_write_that_lands_after_a_new_connection_began_is_recorded_but_not_released` | Save 1 fails. Save 2 holds, then lands. `RecordAsync`, then await `entered`. `await BeginConnectionAsync(None).WaitAsync(Prompt)`, which completes because no release is in progress. Release the save. Wait for the Warning "was not released before its connection ended". After `Settle`: `Saved.Count == 1`, `Abandoned == 0`, exactly one such Warning, and exactly one Information containing "recorded after 2 attempts". | as V1 |
| V3 | `A_new_connection_does_not_begin_while_a_landed_write_is_still_being_released` | Save 1 fails and save 2 lands. `OnAbandoned` sets `releasing`, then awaits `acknowledged`. `RecordAsync`, then await `releasing`. `var beginning = BeginConnectionAsync(None);` After 100 ms, `beginning.IsCompleted` is false, with the message "a new connection began while a release was still choosing its connection". Set `acknowledged`, then `await beginning.WaitAsync(Prompt)`. `Abandoned == 1`, and there is no Warning "was not released before its connection ended". | as V1 (without the gate, `beginning` completes at once) |
| V4 | `A_delivery_recorded_after_a_new_connection_began_is_retried_and_released_as_before` | `await BeginConnectionAsync(None)` first. Saves fail, fail, land. `RecordAsync`, then wait for `Abandoned == 1`. `Saved.Count == 1`, and there is no Warning "was not released before its connection ended". | as V1 |
| V5 | `Stopping_waits_for_a_first_write_already_running_and_releases_its_delivery_before_returning` | Save 1 holds, then lands. `var recording = RecordAsync(...)`, not awaited, then await `entered`. `var stopping = StopAsync();` After 100 ms, `stopping.IsCompleted` is false, with the message "stopping returned while a first write was still in flight". Release the save, `await stopping.WaitAsync(Prompt)`, then read `releasedWhenStopped = Abandoned` **immediately**. `await recording.WaitAsync(Prompt)`, then `Settle`. `releasedWhenStopped == 1`, with the message "the first write landed but its delivery was not released before stopping returned". `Abandoned == 1`, `Saved.Count == 1`, and there is no shutdown Warning. | `StopAsync` waits only for retries, so it completes at once |
| V6 | `A_release_that_throws_after_the_first_write_is_logged_and_does_not_escape` | Save 1 lands. `OnAbandoned` throws `new ObjectDisposedException("MqttClient")` **synchronously**, as MQTTnet's `Send` does on a cleaned-up client. `var escaped = await Record.ExceptionAsync(() => RecordAsync(...))`. `escaped` is null, with the message "the release's failure escaped to MQTTnet, whose dispatch loop drops it without a trace". Exactly one Warning "releasing its delivery failed". After `Settle`: `Attempts == 1`, `Saved.Count == 1` and `Abandoned == 1`. | the inline release is unguarded, so `ObjectDisposedException` escapes |
| V7 | `Recording_returns_after_the_first_attempt_even_when_the_retry_has_no_backoff` | `InitialBackoff = MaximumBackoff = TimeSpan.Zero`, `MaximumRetryWindow` one minute. Every save fails **without yielding** (`OnSave = _ => Task.FromException(Fail())`). `var recording = Task.Run(() => Recorder.RecordAsync(...));` `(await Task.WhenAny(recording, Task.Delay(TimeSpan.FromSeconds(1)))) == recording` is true, with the message "recording did not return: the retry ran on the caller's thread, which is MQTTnet's dispatch task". Then wait for `Attempts >= 3`, which shows the retry runs elsewhere. The harness's `StopAsync` ends it at its next zero delay. | the retry runs synchronously inside `RecordAsync` and never returns |

V5 turns green from finding B's change alone, V6 from C's, V7 from G's, and V1-V4 from A's. That one-to-one mapping is what makes the
counterfactuals below readable.

### Infrastructure: new `tests/EventIngestion.Infrastructure.Tests/MqttSubscriberAcknowledgementTests.cs` (revision 3, T020)

These two drive the **real** `MqttSubscriberHostedService` and the **real** MQTTnet client against a broker hand-written on the
loopback, following `MqttClientWasConnectedContractTests`: no Docker, no Aspire stack, no mosquitto. They are the only tests that see
the wire, which is where FR-014's hazard lives, and they pin the subscriber's wiring that V1-V5 cannot reach. They are not
integration tests, so no shard filter changes.

The harness lives in the file, nested and private:
- **`LoopbackBroker`.** A `TcpListener` on `IPAddress.Loopback`, port 0. Its `AcceptAsync(bool sessionPresent)` returns a
  connection that does the following, all MQTT 3.1.1, with the remaining length read and written as the standard variable-length
  integer:
  - It reads the CONNECT (first byte `0x10`) and writes the CONNACK `20 02 <sessionPresent ? 01 : 00> 00`.
  - It reads the SUBSCRIBE (first byte `0x82`), takes its packet identifier from the first two bytes of the variable header, and
    writes the SUBACK `90 03 <id hi> <id lo> 01`.
  - It then reads every further packet until end of stream, in arrival order, keeping each packet's first byte and, for a PUBACK
    (`0x40`), its packet identifier. A DISCONNECT is `e0 00`.
  - It exposes `PublishAsync(ushort packetIdentifier, string topic, byte[] body)`, which writes `0x32`, the remaining length, the
    topic's length as two bytes, big-endian, then the topic in UTF-8, the identifier as two bytes, big-endian, then the body. It also
    exposes `Close()`, a `Received` snapshot, and an `Ended` task.
- **The subscriber, built as production builds it.**
  - `MosquittoConnectionFactory`, with `MosquittoOptions { Host = "127.0.0.1", Port = <listener port>, KeycloakUrl =
    "https://keycloak.test", ClientSecret = "a-secret" }`, and an `MqttTokenProvider` over a stub Keycloak (**copy**
    `StubHttpClientFactory` and `StubKeycloak` from `MosquittoConnectionFactoryTests`).
  - An `IIngestChannel` whose `WriteAsync` fails the test, because no well-formed delivery is sent.
  - An `IServiceScopeFactory` over a **copied** `Ledger`, registered scoped.
  - An `IClock`.
  - `IngestRetryOptions { InitialBackoff = 5 ms, MaximumBackoff = 20 ms, MaximumRetryWindow = 1 min }`.
  - `RecordingLogger<MqttSubscriberHostedService>` from `Fakes/`.
- Every wait is a condition with a deadline (ADR-0150): 10 s for a reconnect, because the loop's backoff is about 1 s, and 5 s
  otherwise. A `finally` calls `StopAsync(CancellationToken.None)` and `Dispose()` on the subscriber, then stops the listener.

| # | Test | Steps → assertion | Red on T018 because |
|---|---|---|---|
| W1 | `A_retry_pending_when_the_connection_drops_never_acknowledges_on_the_next_connection` | 1. Every save fails. Start the subscriber and accept connection 1 (session present 0). 2. Publish packet **7** on `fab/hamburg/plc/dev-1`, body `{not json`. 3. Wait for `Attempts >= 2`: the first attempt failed and a retry is running. 4. Close connection 1. 5. Accept connection 2 (session present 1) and wait until its SUBSCRIBE is answered. 6. Let saves land. 7. Wait 500 ms (25 × `MaximumBackoff`). Connection 2 received **no** PUBACK, with the message "a PUBACK for packet 7 went out on a connection that never delivered it; a real broker releases whatever that connection's packet 7 is". Connection 1 received no PUBACK either. | The retry lands after step 6 and acknowledges through the client's current connection, so connection 2 receives `40 02 00 07` (spec premise 13) |
| W2 | `A_first_write_that_lands_while_stopping_is_acknowledged_before_the_client_disconnects` | 1. Save 1 holds, then lands. Start the subscriber and accept connection 1. 2. Publish packet **9** on `fab/hamburg/plc/dev-2`, body `{not json`. 3. Await `entered`: the first write is in flight on MQTTnet's dispatch task. 4. `var stopping = subscriber.StopAsync(CancellationToken.None);`, wait 200 ms, then release the save (in a `finally`). 5. `await stopping.WaitAsync(10 s)`, then wait for connection 1's `Ended`. Connection 1's packets, in order, contain a PUBACK for 9 **before** the DISCONNECT, with the message "a dead letter written while stopping was not acknowledged before the client disconnected, so the broker keeps the delivery and it is recorded again on the next connection". | `StopAsync` does not wait for the first write, so DISCONNECT goes out first. The PUBACK then fails on the closed connection (spec premise 14), and connection 1 receives DISCONNECT and no PUBACK |

The test-writer reads the red output to confirm that it is the stated cause. In W1, that the PUBACK arrived **on connection 2**. In
W2, that DISCONNECT arrived with no PUBACK. Not a harness failure, such as a CONNECT that was never read.

### Integration: new `tests/Integration.Tests/EventIngestion/EveryUnparseableDeliveryIsDeadLetteredIntegrationTests.cs`

`[Collection(AspireCollection.Name)]`. The publish, connect and poll helpers are **copied** from
`MissingPayloadIsDeadLetteredIntegrationTests` (that file stays untouched), with `WithPayload(byte[])` for I1. Each topic carries a unique
device segment. Each wait is a condition with a deadline of about 45 s (ADR-0150). The class is added to
`tests/Integration.Tests/ci-shards/shard-1.filter`, the shard with the fewest classes. A class in no filter fails `integration-shard-coverage`.

| # | Test | Red on T001 because | Green asserts |
|---|---|---|---|
| I1 | `A_binary_body_containing_nul_bytes_is_dead_lettered_as_base64` | 22021 on `raw_payload`, so no row appears | The row for the topic: `raw_payload = "base64:" + Convert.ToBase64String(bytes)`, `fab = 'hamburg'`, `reason = 'ParseFailure'`, and `error` starts with `envelope parse failed:` |
| I2 | `A_delivery_on_a_topic_longer_than_the_column_is_dead_lettered_under_the_cut_topic` | `DeliveryTopic.From` throws, so no row | A row `WHERE topic = <first 255 characters> + '…'`, with `fab = 'hamburg'` and `raw_payload` verbatim |
| I3 | `A_parse_error_that_quotes_a_nul_is_dead_lettered_with_the_nul_escaped` | 22021 on `error`, so no row | `error` contains `$.a\u0000b` as literal text, and `raw_payload` is the published text verbatim |
| I4 | `A_dead_letter_write_that_fails_is_retried_without_a_reconnect` | No retry happens, so no row after the table recovers | See the steps below |

**I2 does not discriminate FR-004, and revision 1 implied it did.** Its device segment is cut, but the fab segment is not. The dev
ACL (`src/AppHost/mosquitto/acl.txt`) lets a publisher write only `fab/<fab>/plc/#` and `fab/<fab>/inference/#`, so the first three
levels and their separators take at most 22 characters, and no 255-character cut can remove a separator. I2 still pins FR-002 end to end, and that the
cut topic is the one stored. S1 carries FR-004.

I4's steps:

1. Capture the logs of `event-ingestion`.
2. `ALTER TABLE dead_letters ADD CONSTRAINT dead_letters_refuse_probe CHECK (false) NOT VALID`. Every new insert then fails with 23514,
   while the table's OID and existing rows are untouched.
3. Publish `{not json <guid>`.
4. Wait until the log contains `Failed to capture dead letter for topic '<topic>'`.
5. In a `finally`: `ALTER TABLE dead_letters DROP CONSTRAINT IF EXISTS dead_letters_refuse_probe`.
6. Wait for the row. On T001 the assertion message is "the dead letter was never written after the table accepted writes again".

I4 alters a shared table. That is safe for the same reason `PoisonDeliveryEscapeIntegrationTests` may drop a partition: the collection
runs its classes one after another, and the `finally` restores the table. It does not depend on auto-prepared statements, because a
`CHECK` is evaluated at execution.

### Guards that pass unmodified

- `tests/EventIngestion.Domain.Tests/DeadLetter/DeadLetterValueObjectTests.cs`: `From` still refuses an over-long topic or reason and keeps
  a raw payload verbatim.
- `tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeParsingTests.cs`, `MqttEnvelopeRefusalCharacterisationTests.cs`, and
  `PersistenceLoopHostedServiceTests*.cs`.
- `tests/Architecture.Tests/Persistence/EventIngestionRegistrationCharacterisationTests.cs`, `EventIngestionRouteTableCharacterisationTests.cs`,
  `PrimitiveBoundaryTests.cs`, and `EventIngestion.Infrastructure.Tests/EventIngestionModelCharacterisationTests.cs` (no schema change).
- Integration: `MissingPayloadIsDeadLetteredIntegrationTests`, `PoisonDeliveryEscapeIntegrationTests`, `DeadLetterFabScopingIntegrationTests`,
  `DeadLetterReasonIntegrationTests`, `RestartLosesNothingIntegrationTests`, and `MqttResubscribeAfterBrokerOutageIntegrationTests` (in CI).
- *(rev 3)* Everything this spec already committed is now frozen too. That is `StorableDeadLetterValueObjectTests`, both
  `*AdversarialTests.cs` files, `ParseFailureRecorderTests.cs` (U1-U12), `UnparseableDeliveryTests.cs` (S1-S2) and
  `EveryUnparseableDeliveryIsDeadLetteredIntegrationTests.cs` (I1-I4). The subscriber's wiring change must also leave
  `MqttConnectionLoopTests`, `MqttClientWasConnectedContractTests` and `MosquittoConnectionFactoryTests` green and unmodified.

### Counterfactuals (SC-002), run after green and reverted

1. In `RawPayload.FromBody`, return `Encoding.UTF8.GetString(body)` unconditionally. D2-D5 go red, and so does I1 if the stack is up.
2. In `ParseFailureRecorder`, log the inline failure and return without starting the retry. U2, U4, U6-U10 and I4 go red.
3. Await the retry inside `RecordAsync`. U3 goes red: it times out at 1 s.
4. *(revision 2)* In `ToUnparseableDelivery`, read the fab from the cut topic (`TryParseFab(truncated.Value)`). S1 goes red with a
   null fab, and I2 stays green, which shows why S1 exists.
5. *(revision 2)* Make `ParseFailureRecorder.Dispose` dispose the source without cancelling it. U11 goes red.
6. *(revision 2)* Open one scope for the retry loop and reuse it across attempts. The adversary's
   `Every_attempt_has_its_own_unit_of_work_so_a_landed_retry_never_carries_an_earlier_attempts_row` goes red.
7. *(revision 3)* In `ReleaseAsync`, skip the generation check. V2 goes red. W1 stays green, because the old retry ends at its wake
   before it can land, which shows why V2 exists.
8. *(revision 3)* In the retry loop, skip the generation check after the delay. V1 goes red. W1 stays green, because the release still
   refuses.
9. *(revision 3)* In `BeginConnectionAsync`, advance the generation without taking the gate. V3 goes red.
10. *(revision 3)* Make `BeginConnectionAsync` cancel the stopping source instead of advancing a generation. V4 goes red (and V1, on
    the Warning's text).
11. *(revision 3)* In the subscriber, do not attach `ConnectingAsync`. W1 goes red.
12. *(revision 3)* Make `RecordAsync` stop tracking its first attempt. V5 and W2 go red.
13. *(revision 3)* In the subscriber, stop the recorder after `TryDisconnectAsync` instead of before. W2 goes red.
14. *(revision 3)* Make the first attempt's release unguarded again, as in revision 2. V6 goes red.
15. *(revision 3)* Remove `await Task.Yield()` from the retry. V7 goes red.

### Adversary (T008, `b9073875`)

There are two files, `StorableDeadLetterValueObjectAdversarialTests.cs` and `ParseFailureRecorderAdversarialTests.cs`, and they stay
unmodified. Against a fix written as revision 1 describes, every test was green, and 41 of 42 wrong fixes were caught. The full
mutation matrix is in the adversary's report. The one survivor, R21 (the pending set in a plain `List`), is a data race no test
reaches reliably, so this plan's *Concurrency contract* makes it a stated requirement. Revision 2 changes no behaviour those tests
pin. It states, as requirements, the behaviours they forced:
- release on a landing during stop;
- a unit of work per attempt;
- the `try` around the whole attempt;
- escalation state per retry.

## Verification (phase 5)

- `dotnet test tests/EventIngestion.Domain.Tests tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests` passes, and the output
  names D1-D10, U1-U12, S1-S2, V1-V7, W1-W2 and both adversary files. `dotnet build -c Release` is clean, and `dotnet format --verify-no-changes` passes on the touched projects.
- `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~EveryUnparseableDeliveryIsDeadLetteredIntegrationTests"` passes I1-I4
  locally if a stack boots. Otherwise CI shard 1 shows them.
- **End to end** (`/verify` decides). Run the AppHost, then:
  1. Publish the bytes `08 00 12 05` to `fab/hamburg/plc/verify-<n>` as `scenario-simulator`, with a JWT from the realm, the way the
     integration helpers do. `GET /events/dead-letters?reason=ParseFailure` as a hamburg operator then lists `rawPayload`
     `"base64:CAASBQ=="`.
  2. Run I4's constraint step by hand with `psql` against `event-ingestion-db`, publish `{not json`, watch the Error line, then drop the
     constraint. "recorded after N attempts" follows within ten seconds, and the row is listed.
  3. On `develop`, step 1 lists nothing and logs `Failed to capture dead letter`, and step 2 never writes the row.
  4. *(rev 3, optional; `/verify` decides)* Repeat step 2, but restart the `mosquitto` resource while the constraint is still in
     place. Expect the Warning "was not released before its connection ended" for the topic. After the constraint is dropped, expect
     exactly one row for the topic, which comes from the broker's resend. W1 is the deterministic form of this step.
     The resend needs a broker that keeps its session: freeze it (`docker pause`) rather than restart it. An Aspire restart in the
     ephemeral lane recreates the container without a `mosquitto-data` volume, answers `CONNACK (0, 0)` and resends nothing, which is
     *Risks*' "a broker that lost the session" (observed in phase 5).

## Risks

- **A stale PUBACK after a reconnect.** *(Rewritten in revision 3.)* Revision 2 called this pre-existing on both paths. On this
  path it was not: the first attempt cannot cross connections, and only the retry this spec added could (spec premise 13). FR-014
  now closes it here: a release happens only under the gate, and only while its delivery's connection is the current one. The
  persistence loop keeps the pre-existing exposure for well-formed events, so its ingest channel and `carried` list can still
  acknowledge on a later connection. That is a follow-up issue (spec *Out of scope*), not this fix.
- **Many pending retries in a long outage.** Each one polls the database every `MaximumBackoff`. *(rev 3)* The count is bounded by
  one connection's in-flight window. For at most one `MaximumBackoff` after a reconnect, two windows overlap. With one full window
  of parse failures pending, that is about 200 attempts a second against a database that is down. Accepted, because parse failures
  are rare and such an attempt fails fast with a refused connection. A single shared retry loop would be gentler, at the price of
  more code. Revisit only if it is observed.
- *(rev 3, findings B, D and E)* **Stopping takes as long as a first write already running.** Stopping now waits for it (FR-009),
  bounded only by Npgsql's connect and command timeouts. This is not a new wait: MQTTnet's `DisconnectAsync` already waited for the
  same write, with no timeout, after it had closed the connection (spec premise 14). What changes is that the acknowledgement now
  goes out first. If a pod's termination grace period runs out first, the process is killed with the delivery unacknowledged, and
  the broker keeps it. Nothing is lost.
- *(rev 3)* **The release gate is held across a PUBACK send.** A release waits only behind another release or a connection boundary.
  A PUBACK on a live connection is one small write. One attempted after `Cleanup` throws at once on the null adapter, so the gate is
  never held on a dead socket.
- *(rev 3)* **A broker that lost the session.** A retry that ends at the boundary leaves no dead letter if the broker never resends
  (*Connection contract*). The broker has then already lost the delivery itself.
- **Memory held by pending retries (new with this fix; accepted, with a follow-up).** Before the fix, an unrecorded delivery cost a
  slot and nothing else, because nothing kept its event args. Now a pending retry holds two things for the length of the outage:
  - The `UnparseableDelivery`. Its `RawPayload` is a UTF-16 string. For text that is at most 2 × *N* bytes for an *N*-byte body. For
    base64 it is 2 × (4/3) × *N* ≈ 2.7 × *N*.
  - The `MqttDeliveryCompletion`. It holds MQTTnet's event args, which keep the application message alive, and with it up to *N*
    more bytes.

  That is about 3.7 × *N* bytes per pending retry. Nothing on our side caps *N*: `Payload`'s 64 KB limit applies to the `payload`
  field of a well-formed envelope, not to the MQTT body, and `src/AppHost/mosquitto/mosquitto.conf` sets no size limit. So *N* is
  bounded only by MQTT 3.1.1's 268,435,455 bytes.

  | Body size *N* | Per pending retry | One full window (2000 pending) |
  |---|---|---|
  | 64 KiB | ≈ 235 KiB | ≈ 460 MiB |
  | 1 MiB | ≈ 3.7 MiB | ≈ 7.2 GiB |

  *(rev 3)* A reconnect no longer adds a window. Old retries drop their delivery at their next wake (FR-014), so two windows coexist
  for at most one `MaximumBackoff`.

  **Accepted for this slice**, for three reasons:
  - It needs a database outage to coincide with a stream of large, unparseable bodies from publishers the ACL already trusts.
  - Its worst outcome loses nothing. That outcome is event-ingestion being killed for memory, and an unacknowledged delivery stays
    with the broker's persistent session and is resent after the restart, which is ADR-0175's "block, don't shed".
  - The alternative to holding the body is releasing it unrecorded, which FR-005 forbids. The body cannot be re-fetched, because
    mosquitto resends only on reconnect.

  **Follow-up issue** (spec, *Out of scope*): a broker size limit. That is a mosquitto configuration decision in #3301's file, and it
  must be weighed against ADR-0175 before it is made. It is **not** made here.
- **`IngestRetryOptions` unvalidated (#3350).** A zero backoff spins this retry like the persistence loop. U5 pins the rate with the
  configured options, and #3350 owns validation. *(rev 3, finding G)* The spin is now always on a thread-pool thread and never on
  MQTTnet's dispatch task (FR-007, V7), so it burns a core rather than stopping ingestion.

## Revision 2

After the adversarial pass (`b9073875`). No ADR is needed. Every delta below either refines spec 020 FR-001 within its own words
(release only what is recorded) or states an implementation contract.

| # | Finding | Resolution |
|---|---|---|
| R2-1 | FR-009 forbade acknowledging a retry write that lands while stopping. That guarantees a duplicate row on reconnect and contradicts the adversary's `A_retry_write_that_lands_while_stopping_is_released_once_and_before_stopping_returns`. | FR-009 now says "without acknowledging an **unrecorded** delivery". A landed write is released exactly once, before `StopAsync` returns. Step 2's success branch does not consult the token. |
| R2-2 | Revision 1 asked for a fresh `Capture` per attempt but not for a fresh scope. A reused `DbContext` keeps a failed save's rows and inserts them all on the first success. | FR-006 and step 0 now require one scope per attempt, disposed when the attempt ends, and a `try` around the whole attempt. |
| R2-3 | Revision 1 implied that I2 tested FR-004. It cannot: under the dev ACL no cut removes a separator. | New pure `ToUnparseableDelivery` on the subscriber, the single site that derives the fab. **S1** discriminates FR-004, and **S2** pins the wiring at unit level (T016 stub, T017 tests). Counterfactual 4. The full-topic log line is recorded as holding by construction, with no test. |
| R2-4 | `Dispose` before `StopAsync` left retries holding a token that never cancels, and `stopping.Token` threw after `Dispose`. | *Lifecycle contract*: both calls cancel if not already cancelled, `Dispose` cancels before disposing and does not wait, and the token is copied once at construction. New FR-013, **U11-U12** (T017) and counterfactual 5. |
| R2-5 | The memory held by pending retries was unbounded and unstated, and the "never more retries than slots" bound was wrong across reconnects. | *Risks*: about 3.7 × *N* per retry, (*k* + 1) × 2000 retries, worked figures. Accepted with reasons. The broker size limit is a follow-up issue, not made here. |
| R2-6 | Escaping NUL in the reason is ambiguous against a literal `\u0000`. | Deliberate, stated in FR-003, and added under *Rejected alternatives*: the reason is read by people, and the payload is the evidence, encoded reversibly. |
| R2-7 | The R21 survivor: a pending set in an unlocked `List` races, and no test reaches it reliably. | *Concurrency contract*: a `ConcurrentDictionary<Task, byte>`, add then attach the removal, and await a copy. Phase 6 checks it by reading. |
| — | The test-writer's renames: `TransientDatabaseException` (S3376) and no `Stored` counter (S1144). | Right. The plan's vocabulary now uses them, and nothing depended on the old names. |

## Revision 3

After phase 6 read `dd443845`. Every finding was checked against the code and against MQTTnet v5.2.0's source
(`Source/MQTTnet/MqttClient.cs`, `Receiving/MqttApplicationMessageReceivedEventArgs.cs`, `Internal/TaskExtensions.cs`,
`MqttClientFactory.cs`). **No ADR is needed** (spec header): FR-014 applies MQTT 3.1.1's packet-identifier scope under ADR-0096 and
spec 020 FR-001. The two ADR-0049 deviations are recorded in *Constitution and ADR check*.

| # | Finding (phase 6) | Verified? | Decision |
|---|---|---|---|
| A | A background retry outlives its connection, and its late PUBACK lands on the next one. | **Yes, and it was introduced here.** `AcknowledgeAsync` → `AcknowledgeReceivedPublishPacket` → `Send` reads the client's current `_adapter`, and `MqttConnectionLoop` reuses one `IMqttClient` (spec premise 13). The first attempt cannot cross, because `DisconnectCore` awaits the dispatch task before `Cleanup`. | **Fix here.** FR-014. A connection generation is captured per delivery and advanced from `ConnectingAsync`, which `ConnectAsync` awaits before it creates the adapter, under a release gate. A stale retry ends at its wake, and a stale release is skipped and logged. Tests V1-V4 and W1. Counterfactuals 7-11. |
| B | Stopping does not wait for first attempts already running. | **Narrower than stated.** MQTTnet's `DisconnectAsync` does wait for the handler in flight, but only after it has sent DISCONNECT and closed the adapter. So the first write's PUBACK fails on the closed connection; it does not go through a disposed client. A retry started while stopping ends synchronously at its first delay before the disconnect completes. The outcome is a second row on the next connection, not a loss (spec premise 14). | **Fix here.** The first attempt is tracked like a retry, and `StopAsync` waits until nothing tracked is still running. The bound is one write's own duration, which is the wait MQTTnet's disconnect already imposed; no new bound is added. Its PUBACK now goes out before DISCONNECT. FR-009 is extended. Tests V5 and W2. Counterfactuals 12-13. |
| C | The first attempt's release is unguarded, and "MQTTnet logs it" is false. | **Yes.** `new MqttClientFactory()` uses `MqttNetNullLogger`, and `ProcessReceivedPublishPackets` drops `ObjectDisposedException` and `OperationCanceledException` silently. | **Fix here.** One guarded `ReleaseAsync` serves both attempt kinds. It logs `ParseFailureReleaseFailed` and never repeats the write. FR-010 is extended. Test V6. Counterfactual 14. |
| D | ADR-0049: `RecordAsync` and `StopAsync()` take no token, and the subscriber's stop ignores the host's. | **Yes.** | **Accept, recorded** in *Constitution and ADR check* with the reasons. The host token is not threaded: the wait it would bound is one write, and MQTTnet's disconnect after it is unbounded anyway. The new `BeginConnectionAsync` takes a token. |
| E | The first attempt has no timeout, and the summary says dispatch is "never held". | **Yes.** | **Accept, and correct the summary.** It is pre-existing, and the deliveries held behind it could not be stored during the outage anyway. A timeout would cancel commits that may land. Spec *Out of scope* and *Rejected alternatives*. |
| F | A retried commit that landed but reported failure is written again under a new identifier. | **Yes.** `dead_letters`' only key is `dead_letter_id`. | **Accept**, with #3349's class: duplicates, never loss. The note text for #3349 is in spec *Out of scope*. |
| G | With a zero `InitialBackoff`, the retry runs on MQTTnet's dispatch task. | **Yes.** The fakes' saves fail without yielding, and `Task.Delay(Zero)` completes synchronously. | **Fix here.** `await Task.Yield()` as the retry's first statement (FR-007). Test V7. Counterfactual 15. The note text for #3350 is in spec *Out of scope*. |
| H | `Because()` cuts with `text[..512]`. | **Yes, and latent.** `IngestEventErrors.cs` quotes only bounded value objects. A U+0000 would also reach `varchar` unescaped. | **Follow-up issue.** It is a different path in a file this PR does not touch. The issue text is in spec *Out of scope*. |
| I | While stopping, MQTTnet auto-acknowledges deliveries after the handler is removed. | **Yes**, pre-existing. `AutoAcknowledge` defaults to `true`. This PR widens the window. | **Follow-up issue.** The text is in spec *Out of scope*. |
| J | `RawPayload` repeats `"base64:"u8`, orders its constant oddly, and has a stale summary. `ReleaseAsync` logs "released" before it releases. `StopAsync` clears fields as if the service could restart. | **Yes.** | `RawPayload`: **fix here** as a behaviour-preserving refactor in its own commit (T023, D-tests as characterisation). The release log: **fix the text, not the position.** "recorded after N attempts." stays before the release, because moving it after would make the frozen U2 race its own poll. The field clearing: **accept**. It serves `Dispose`, and the generic host does not restart hosted services. |

**Deviation from the plan as written (found in T022).** The first attempt is tracked *before* it starts, not after, in `RecordAsync`: a `TaskCompletionSource` is completed once the task is in the pending set, and the attempt awaits it first. Tracked after, `StopAsync` could snapshot an empty set in the moment between the write signalling that it began and `TryAdd` running, then disconnect with the write unreleased. W2 was red in Release for exactly that reason, and green in Debug.
