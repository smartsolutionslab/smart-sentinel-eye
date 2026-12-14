# Implementation Plan: A missing `occurredAt` is refused at the door

**Branch**: `fix/3319-missing-occurred-at` | **Date**: 2026-12-14 | **Spec**: [spec.md](./spec.md) | **Issue**: #3319

## Summary

Both ingest wire shapes declare `occurredAt` as a non-nullable `DateTimeOffset`, so System.Text.Json turns an absent field into
`0001-01-01T00:00:00Z`, which nothing refuses. The fix makes the member nullable on both shapes, so absence is visible where it happens,
and refuses a missing value at the point each path already converts wire fields into value objects. The refusal is an
`ArgumentException`, which both paths already catch: MQTT turns it into a dead letter and a release, HTTP into
`400 EVENT_INVALID_INPUT`. Four production files, two lines of logic. No domain, contract, schema or configuration change.

## Constitution and ADR check

| Rule | How this plan meets it |
|---|---|
| §II value objects, primitives (ADR-0139/0140) | Scope is the domain model. The two changed types are Infrastructure and Api wire shapes; `PrimitiveBoundaryTests` does not cover them. The domain `OccurredAt` is untouched. |
| ADR-0141 NRT, `Option<T>` | Nullable is the native vocabulary at the wire in Infrastructure and Api; that is the rule's stated exemption. No Domain or Application signature changes. |
| ADR-0105 guards | A missing wire field is a deserialisation failure, which ADR-0105 excludes from `Ensure` by name ("Parse / format / deserialization failures … keep throwing `ArgumentException`"). `Ensure` also has no nullable-struct overload, and adding one to `Shared.Kernel` for one need would be speculative (ADR-0036). |
| Existing pattern, reused | `src/Automation/Api/RulesEndpoints.Actions.cs:23-38`: a nullable request member (`int? DurationMs` among them), `?? throw new ArgumentException("X is required …")`, caught by the endpoint's `ArgumentException` branch. Same shape here. |
| ADR-0047/0089 error shape | HTTP reuses the endpoint's existing `catch (ArgumentException)` → `Results.Problem(title: "EVENT_INVALID_INPUT", detail, 400)` (`EventsEndpoints.Writes.cs:54-59`), which is the same rendering `ApiErrorResults.ToProblem` produces. |
| ADR-0142 idempotency | The refusal sits in the envelope parse, which runs before `IdempotentRequest.ExecuteCreateAsync`, so a refused request reserves no key. Fingerprints of requests that carry `occurredAt` are byte-identical before and after (measured, spec *Edge Cases*). |
| §VIII, spec 512 | A refused MQTT delivery returns `ParseResult(null, reason)`, and `OnMessageReceived` routes every such result to `CaptureDeadLetterAsync` → `ParseFailureRecorder` (record, then release on the delivering connection). Nothing about that road changes. |
| §III boundaries | EventIngestion only. No project reference changes. |
| §IV latency | Leg *Event → overlay state*. One `HasValue` test per delivery and per request. No figure moves (spec header). |
| §Testing, ADR-0139/0144 | Behaviour-changing: **red**. Guards that pin neighbouring behaviour are listed separately and must pass unmodified. |
| ADR-0103 | No integration test (spec A5). |
| ADR-0084 metrics | `ToEnvelope` and `ManualEnvelope` grow by zero lines; the `?? throw` sits inside an existing argument. |

**No ADR is written.** Spec 006 FR-014 already decides the behaviour.

## Where the change lives

Bounded context: **EventIngestion**. Layers: **Infrastructure** (MQTT) and **Api** (HTTP). Domain, Application, `Shared.Contracts`,
migrations, AppHost, realm and frontends are untouched.

### Infrastructure: MQTT

1. `src/EventIngestion/Infrastructure/Ingress/MqttIngressPayload.cs` — `DateTimeOffset OccurredAt` becomes `DateTimeOffset? OccurredAt`.
   The `[property: JsonPropertyName("occurredAt")]` attribute stays.
2. `src/EventIngestion/Infrastructure/Ingress/MqttSubscriberHostedService.cs`, `ToEnvelope`, the `OccurredAt.From(...)` argument
   (`:273`, inside the `try` whose `catch (ArgumentException ex)` at `:276` returns `envelope rejected: {ex.Message}`):

   ```csharp
   OccurredAt.From(payload.OccurredAt ?? throw new ArgumentException("occurredAt is required and was absent or null.")),
   ```

   Positional evaluation keeps the existing precedence: `payload` (judged in the block above), then `eventId`, then `kind`, then
   `occurredAt`.

### Api: HTTP

3. `src/EventIngestion/Api/Requests/IngestManualEventRequest.cs` — `DateTimeOffset OccurredAt` becomes `DateTimeOffset? OccurredAt`.
4. `src/EventIngestion/Api/EventsEndpoints.Writes.cs`, `ManualEnvelope`, the `OccurredAt.From(...)` argument (`:129`):

   ```csharp
   OccurredAt.From(body.OccurredAt ?? throw new ArgumentException("occurredAt is required and was absent or null.")),
   ```

   `ManualEnvelope` is called inside the handler's `try` (`:50-59`), after `AdmitManualCallerAsync` and before
   `ExecuteCreateAsync`. Positional evaluation keeps `deviceId`, then `kind`, then `occurredAt`, then `payload`.

### Constraints on the fix

- **The message is exact**: `occurredAt is required and was absent or null.` Use the message-only constructor. A `paramName` would
  append `(Parameter '…')` to an operator-facing reason and would trip CA2208, since `occurredAt` is not a parameter of either method.
- **The check stays at the argument position.** Not at the top of the handler, not in admission, not in a new validator. Four existing
  characterisation facts send bodies without `occurredAt` and pin what wins over it (*Guards*). Moving the check earlier turns them red.
- **No comment is needed.** `?? throw new ArgumentException("… is required …")` says what it does. If one is added, it is one line of
  *why* and names no spec, task or issue (CLAUDE.md, comments rule).
- The webhook branch (`:246`, `body.OccurredAt ?? clock.UtcNow`) is not touched.

### Messaging

No domain event or integration event changes. A refused MQTT delivery raises nothing and is recorded as a `DeadLetter` with
`DeadLetterReason.ParseFailure` by the existing `ParseFailureRecorder`. A refused HTTP request raises nothing. `FabEventIngestedV1` keeps
its non-nullable `OccurredAt`: after the fix, no event reaches it without a producer-supplied value.

### Rejected alternatives

- **`[JsonRequired]` on the HTTP request.** Binding then fails *before the handler runs*, so the refusal jumps the characterised order
  (key, revoked caller, fab, storage, envelope parse, store). Four existing facts in `EventIngestEndpointCharacterisationTests` send
  bodies without `occurredAt` and would go red: `A_malformed_idempotency_key_is_refused_before_an_invalid_body`,
  `A_fab_without_storage_answers_503_for_that_fab_before_the_body_is_parsed`, `An_invalid_kind_is_refused_with_400_with_the_kind_message`
  and `The_device_is_parsed_before_the_kind`. The answer would also be the framework's `REQUEST_INVALID` (Development) or an empty 400
  (elsewhere), not `EVENT_INVALID_INPUT`. Rejected.
- **`[JsonRequired]` on the MQTT payload only.** It would work (a `JsonException` is caught and dead-lettered), but it is a second
  mechanism for one defect, it is used nowhere in the repository, and it moves `occurredAt` ahead of `payload`, `eventId` and `kind` in
  the refusal order. Rejected for symmetry with the HTTP fix.
- **A domain guard: `OccurredAt.From` refuses `default`.** One line, both paths covered, but wrong in two ways. The domain cannot know a
  field was *absent*, only that a value is `MinValue`, which is a legal instant, so this decides a lower-bound policy by accident
  (follow-up F1). And `OccurredAt.From` is the EF value converter's read side (`EventConfiguration.cs:72`): any year-1 row already in a
  database would throw on materialisation and break `GET /events` for that fab. Rejected.
- **Defaulting a missing `occurredAt` to the clock**, as the webhook path does. Contradicts spec 006 FR-014 for MQTT and manual events,
  and turns a producer's defect into a plausible-looking wrong fact. Rejected.
- **An `Ensure.That(DateTimeOffset?)` overload in `Shared.Kernel`.** One caller pair, a foundational project, a 90% coverage gate, and
  ADR-0105 already exempts this case. Rejected as speculative.

## Tests

**Phase 4a colour: red (behaviour-changing).** R1-R4 must fail on the commit that adds them, for the cause stated. G1-G2 and the listed
existing files are guards: green on that commit and green, unmodified, after the fix.

No visibility change is needed first: `TryParseEnvelope` and `ParseResult` are already `internal`, `InternalsVisibleTo` reaches
`EventIngestion.Infrastructure.Tests`, and `EventIngestionEndpointHost` is `internal` to `Architecture.Tests`, where the new file lives.
All red tests send JSON text, so they compile against `develop` unchanged.

### Infrastructure: `tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeParsingTests.cs` (existing, extended)

Same `Topic` constant and `Encode` helper as the file's existing facts.

- **R1** `A_delivery_whose_occurredAt_property_is_absent_is_rejected_naming_occurredAt` — body
  `{"eventId":"01977f5a-6e3d-7c3a-8f1a-000000000006","kind":"Alarm","payload":{"note":"ok"}}`. Asserts `Envelope` is null and `Error`
  is exactly `envelope rejected: occurredAt is required and was absent or null.`
  **Expected red**: `result.Envelope should be null but was` an envelope whose `OccurredAt` is `0001-01-01T00:00:00.0000000+00:00`.
- **G1** `A_delivery_whose_occurredAt_is_json_null_is_rejected_naming_occurredAt` — same body plus `"occurredAt":null`. Asserts
  `Envelope` is null and `Error` contains `occurredAt` (case-sensitive). Not the exact text: it differs before
  (`envelope parse failed: The JSON value could not be converted to System.DateTimeOffset. Path: $.occurredAt | …`) and after (FR-001).
  **Expected green** before and after.
- **G2** `A_delivery_missing_both_payload_and_occurredAt_is_rejected_for_the_payload` — body with `eventId` and `kind` only. Asserts
  `Error` starts with `payload rejected: `. **Expected green** before and after; pins that the new check did not move ahead of the
  payload.

### Api: new `tests/Architecture.Tests/ManualIngestRequiresOccurredAtTests.cs`

Uses `EventIngestionEndpointHost` exactly as `EventIngestEndpointCharacterisationTests` does: `Caller("dresden")` built with
`EventIngestionEndpointHost.Operator(subject, fabs)`, `host.SendAsync("POST", "/events/manual", …)`, and the expected body via
`EventIngestionEndpointHost.Problem(400, "EVENT_INVALID_INPUT", "occurredAt is required and was absent or null.",
"https://tools.ietf.org/html/rfc9110#section-15.5.1")`. Copy the two small private helpers rather than editing the characterisation
file, which stays byte-identical.

- **R2** `A_manual_ingest_with_no_occurredAt_is_refused_with_400_and_stores_nothing` — body
  `{"deviceId":"press-4","kind":"DoorOpened","payload":{"a":1}}`, no key. Asserts status 400, the exact problem body,
  `Events.Add` never called. **Expected red**: status `201`.
- **R3** `A_manual_ingest_with_a_null_occurredAt_is_refused_with_the_same_400` — same body plus `"occurredAt":null`. Same assertions.
  **Expected red**: a binding failure before the handler. The exact form depends on the host's environment (an empty-bodied 400, or a
  `BadHttpRequestException` escaping `SendAsync`); quote what is observed.
- **R4** `A_keyed_manual_ingest_with_no_occurredAt_reserves_no_key` — R2's body with `Idempotency-Key: key-1`. Asserts status 400, the
  exact problem body, `IdempotencyStore.VerifyNoOtherCalls()`, `Events.Add` never called. **Expected red**: status `201`, and the store
  was asked to begin and complete.

### Guards that pass unmodified (existing; run on the red commit and after the fix)

- `tests/Architecture.Tests/EventIngestEndpointCharacterisationTests.cs` — whole file. Four facts send bodies without `occurredAt` and
  pin that admission, `deviceId` and `kind` are judged before it (named under *Rejected alternatives*). The happy-path facts pin that a
  complete body is stored with the `occurredAt` sent and that the keyed write's fingerprint is computed from the bound body.
- `tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeRefusalCharacterisationTests.cs` — whole file. Exact refusal texts, the
  precedence, and `A_well_formed_delivery_maps_every_field_to_its_own_slot`.
- `tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeParsingTests.cs` — the five existing facts.
- `tests/Architecture.Tests/EventIngestionRouteTableCharacterisationTests.cs` — the route table names `IngestManualEventRequest` by type
  only, so the member's type change does not move it.

Then the full `EventIngestion.*.Tests` and `Architecture.Tests` suites, Release build, `dotnet format --verify-no-changes`.

## Verification (phase 5)

On a booted Aspire stack:

1. Publish one QoS-1 message to `fab/hamburg/plc/<run-unique device>` whose JSON carries `eventId`, `kind` and `payload` but no
   `occurredAt` (a client-credentials JWT for `scenario-simulator`, as `MissingPayloadIsDeadLetteredIntegrationTests` connects). Observe
   one `dead_letters` row for that topic whose `error` is `envelope rejected: occurredAt is required and was absent or null.`, and no
   `events` row for that device. Publish a well-formed event to the same topic and observe it stored, which shows the refused delivery
   was released and is not holding the window.
2. `POST /events/manual` as `op-dresden@dresden.test` with a body lacking `occurredAt`: `400`, title `EVENT_INVALID_INPUT`, the FR-002
   detail. Repeat with `occurredAt`: `201`.
3. Optionally, on `develop` first: the same publish is stored with `occurred_at = 0001-01-01 00:00:00+00`, which is the defect observed
   rather than read.

## Risks

- **A producer that omits `occurredAt` exists in the field.** Its events move from stored-wrongly to dead-lettered. That is FR-014, and
  the dead-letter list names the field, so it is diagnosable (spec A1).
- **Precedence differs between the two paths** for a message that lacks both `payload` and `occurredAt`: MQTT reports the payload, HTTP
  reports `occurredAt`. Each follows its path's existing structure; neither is pinned as a contract beyond G2. Accepted.
- **R3's red form depends on the host's environment.** Either form is red; the test-writer quotes what it sees (*Tests*, R3).

## Follow-ups (not in this slice)

- **F1 — a lower bound on `occurredAt`.** Needs a human decision: how old may a buffered gateway's backfill be before an event is
  "invalid" in FR-014's sense? Likely a spec 006 amendment, possibly an ADR. Until then, an explicit year-1 value is still stored and
  published.
- **F2 — the issue text.** #3319's kiosk consequence is wrong (spec premise 5). Worth a one-line correction on the issue when it closes,
  so the closing record does not repeat it.
