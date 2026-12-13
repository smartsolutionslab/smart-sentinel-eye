# Implementation Plan: An unparseable MQTT delivery is always recorded, then released

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3300 | **Lane**: autonomous (ADR-0144)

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
| §VII observability | Four new `[LoggerMessage]`s (ADR-0050). The failure, the escalation, the recovery and the shutdown leftovers are all visible. |
| §VIII trust boundaries | The MQTT body, topic and parser messages are untrusted. This is where they become storable, and nowhere else. |
| ADR-0105 guards | `Ensure.That(value, nameof(value)).IsNotNullOrWhiteSpace()` in both `Truncating` factories. `Ensure.That(...).IsNotNull()` on `RecordAsync`'s arguments. A span cannot be null. |
| ADR-0141 `Option<T>` | Not engaged. The new domain factories take no nullable parameter. `FabIdentifier?` appears only in Infrastructure (the existing `TryParseFab` and the new `UnparseableDelivery` record), where nullable is the house style. |
| ADR-0175 | Unchanged. Nothing is shed: an unrecorded delivery stays unacknowledged, and the broker keeps it. |
| Spec 020 FR-001/004/005/009 | FR-005: release only after recording. FR-006: recovery without intervention. FR-008: the bound is stated and recorded when reached. FR-007: nothing waits on dispatch. |
| ADR-0139 / §Testing | Behaviour-changing, so **red**. |
| ADR-0084 metrics (advisory) | The subscriber is 350 lines today and shrinks, because the capture `try` moves out. The new recorder file stays under 300. Its constructor has four parameters. The subscriber's grows from 6 to 7 (it was already over the advisory 4). |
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
    public Task StopAsync();
    public void Dispose();
}
```

How it behaves:

1. **Inline attempt.** Open a fresh scope, then `deadLetters.Add(Capture(delivery))` and `await deadLetters.SaveAsync(CancellationToken.None)`.
   `Capture` is `DeadLetter.Capture(topic, fab, payload, reason, DeadLetterReason.ParseFailure, null, clock)`.
   - **On success**, `await completion.AbandonedAsync(CancellationToken.None)` and return. It is unguarded, exactly as today's
     `args.AcknowledgeAsync` is: if it throws, MQTTnet logs it and the broker keeps the delivery.
   - **On any exception**, including a token-less OCE, log the existing `DeadLetterCaptureFailed(ex, topic, ex.Message)`, start the
     tracked retry, and return without awaiting it (FR-007).
2. **Tracked retry.** The task is held in a concurrent set until it ends, and it runs on the recorder's `stopping` token. Set
   `backoff = InitialBackoff`, `since = clock.UtcNow`, `attempts = 1`. Then loop:
   - `await Task.Delay(backoff, stopping)`, then attempt again with a **fresh** `Capture` and `SaveAsync(stopping)`.
   - **Success**: log `ParseFailureRecordedAfterRetry(topic, attempts)`, then
     `try { await completion.AbandonedAsync(CancellationToken.None); }`. If that throws, log `ParseFailureReleaseFailed(ex, topic)`.
     The task ends.
   - **`OperationCanceledException` while `stopping` is cancelled** (#3299's rule, from either the delay or the write): log
     `ParseFailureUnrecordedAtShutdown(topic)`. The task ends with no acknowledgement.
   - **Any other exception**: if not yet escalated and `clock.UtcNow - since >= MaximumRetryWindow`, log
     `ParseFailureStillUnrecorded(ex, topic, elapsed)` once. Then `backoff = min(backoff × 2, MaximumBackoff)`, the same doubling as
     `PersistenceLoopHostedService.NoteProgress`.
3. **`StopAsync`**: cancel `stopping`, then `await Task.WhenAll(snapshot of the set)`. It never throws, because every exit inside the
   retry is caught. A `RecordAsync` that arrives after stop still makes its inline attempt. A retry started then ends at its first delay.
4. **`Dispose`**: disposes `stopping`.

Logging uses the **subscriber's** logger, which is passed in, so the log category of the moved lines does not change. The topic logged is
the stored, possibly cut, one: it is what an operator will find in the table.

**`Ingress/MqttSubscriberHostedService.cs`**:

- Constructor: add `IOptions<IngestRetryOptions> retry`. It is already registered in `AddIngestTelemetryAndOptions`, so DI resolves it
  and no registration changes.
- Field: `private readonly ParseFailureRecorder parseFailures = new(scopeFactory, retry.Value, clock, logger);`
- `OnMessageReceived`'s parse-failure branch becomes one call,
  `await CaptureDeadLetterAsync(topic, body, result.Error ?? "unknown parse failure", new MqttDeliveryCompletion(args));`
  followed by `return;`. The conditional `AcknowledgeAsync` goes; the recorder acknowledges.
- `CaptureDeadLetterAsync(topic, body, error, completion)` keeps `RejectingMqttDelivery`, `TryParseFab` and the unattributable counter
  and log exactly as they are. It then returns
  `parseFailures.RecordAsync(new UnparseableDelivery(DeliveryTopic.Truncating(topic), fab, RawPayload.FromBody(body.Span), RejectionReason.Truncating(error)), completion)`.
  Hoist the record into a named local first. Every value is built before the handler returns, so no retry ever touches
  `args.ApplicationMessage`.
- `StopAsync`: `await parseFailures.StopAsync()` goes after `await loop` and before `TryDisconnectAsync`, so no acknowledgement races a
  disposed client. `Dispose` also calls `parseFailures.Dispose()`.
- Comments: rewrite `:135-144` and the removed catch's comment (`:340-343`) to the true why, in one or two lines. A delivery that cannot
  be parsed is recorded, then released, and never released unrecorded. The recorder retries the write itself because mosquitto resends
  an unacknowledged delivery only on reconnect. No spec or issue numbers go in the source.

**`Log.cs`**: four new `[LoggerMessage]` methods (texts are fixed; tests match the quoted phrases):

| Method | Level | Message |
|---|---|---|
| `ParseFailureStillUnrecorded(this ILogger, Exception, string topic, TimeSpan elapsed)` | Error | "Dead letter for topic '{Topic}' is still not recorded after {Elapsed}; its delivery stays unacknowledged and holds an in-flight slot while the write is retried." |
| `ParseFailureRecordedAfterRetry(this ILogger, string topic, int attempts)` | Information | "Dead letter for topic '{Topic}' recorded after {Attempts} attempts; its delivery is released." |
| `ParseFailureUnrecordedAtShutdown(this ILogger, string topic)` | Warning | "Dead letter for topic '{Topic}' was still not recorded at shutdown; its delivery stays with the broker for the next connection." |
| `ParseFailureReleaseFailed(this ILogger, Exception, string topic)` | Warning | "Dead letter for topic '{Topic}' is recorded but releasing its delivery failed; the broker will redeliver it." |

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
**rate** by `MaximumBackoff`. They are bounded in **number** by the broker's in-flight window: a pending retry holds its delivery's slot,
so there can never be more pending retries than slots.

### Rejected alternatives

- **Retry inside the MQTTnet handler.** Dispatch is sequential (premise 11), so every fab's deliveries would wait behind a parse failure
  (spec 020 FR-009). A cause nobody has named yet would then stall ingestion entirely instead of costing one slot.
- **Hand parse failures to the persistence loop.** `IngestDelivery` requires an `EventEnvelope`, and the loop is keyed on
  `EventIdentifier`. Carrying an unparsed delivery would mean reshaping the channel contract for a side path.
- **Escape NUL instead of base64.** That is ambiguous against a payload that already contains the text `\u0000`, and it still mangles
  invalid UTF-8.
- **Register the recorder in DI.** It would change `EventIngestionRegistrationCharacterisationTests` and the log category, and the
  subscriber is its only user. The subscriber already constructs its collaborators with `new` (`MqttConnectionLoop`, `MqttBackoff`).

## Tests

All new-behaviour tests are red against **T001**, a declarations-only commit: the three factories and the recorder exist and throw
`NotImplementedException`, and the subscriber is untouched. A compile error is not the red. Expected values are written into the tests
as literals, not read from the new constants.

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
- `RecordingCompletion : IIngestCompletion`, which counts `Abandoned` and `Stored` (Interlocked) and has an optional `ThrowOnAbandoned`.
- An `AdvancingClock` copy.
- The existing `Fakes/RecordingLogger<T>`.

Options are `InitialBackoff` 5 ms, `MaximumBackoff` 20 ms and `MaximumRetryWindow` 100 ms unless a test says otherwise. Waits poll every
10 ms against a 5 s deadline (ADR-0150). A failing write throws a test-local `TransientDatabaseFailure : DbException`, unless a test says
otherwise.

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

### Counterfactuals (SC-002), run after green and reverted

1. In `RawPayload.FromBody`, return `Encoding.UTF8.GetString(body)` unconditionally. D2-D5 go red, and so does I1 if the stack is up.
2. In `ParseFailureRecorder`, log the inline failure and return without starting the retry. U2, U4, U6-U10 and I4 go red.
3. Await the retry inside `RecordAsync`. U3 goes red: it times out at 1 s.

## Verification (phase 5)

- `dotnet test tests/EventIngestion.Domain.Tests tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests` passes, and the output
  names D1-D10 and U1-U10. `dotnet build -c Release` is clean, and `dotnet format --verify-no-changes` passes on the touched projects.
- `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~EveryUnparseableDeliveryIsDeadLetteredIntegrationTests"` passes I1-I4
  locally if a stack boots. Otherwise CI shard 1 shows them.
- **End to end** (`/verify` decides). Run the AppHost, then:
  1. Publish the bytes `08 00 12 05` to `fab/hamburg/plc/verify-<n>` as `scenario-simulator`, with a JWT from the realm, the way the
     integration helpers do. `GET /events/dead-letters?reason=ParseFailure` as a hamburg operator then lists `rawPayload`
     `"base64:CAASBQ=="`.
  2. Run I4's constraint step by hand with `psql` against `event-ingestion-db`, publish `{not json`, watch the Error line, then drop the
     constraint. "recorded after N attempts" follows within ten seconds, and the row is listed.
  3. On `develop`, step 1 lists nothing and logs `Failed to capture dead letter`, and step 2 never writes the row.

## Risks

- **A stale PUBACK after a reconnect (pre-existing, both paths).** A retry that lands after a reconnect acknowledges a handle from the
  old connection. MQTTnet sends that PUBACK on the current connection with the old packet identifier. mosquitto resends an unacknowledged
  delivery under its original identifier, so this normally releases the resent copy. The copy may already have been acknowledged and
  its identifier reused for a newer message, in which case the newer message is released early. The persistence loop's `carried` list has
  the same exposure today. It is not widened in kind, only in which path can reach it. It belongs with #3349's class.
- **Many pending retries in a long outage.** Each one polls the database every `MaximumBackoff`, so the count is bounded by the in-flight
  window. With a 2000-slot window and only parse failures pending, that is at most about 200 attempts a second against a database that is
  down. Accepted, because parse failures are rare and such an attempt fails fast with a refused connection. A single shared retry loop
  would be gentler, at the price of more code. Revisit only if it is observed.
- **`IngestRetryOptions` unvalidated (#3350).** A zero backoff spins this retry like the persistence loop. U5 pins the rate with the
  configured options, and #3350 owns validation.
