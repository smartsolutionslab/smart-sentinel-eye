# Feature Specification: A missing `occurredAt` is refused at the door

**Feature Branch**: `fix/3319-missing-occurred-at`

**Created**: 2026-12-14

**Status**: Ready for phase 4a. No `[NEEDS CLARIFICATION]` markers remain. Decisions the lane could not ask about are recorded as
marked assumptions (A1-A5).

**Issue**: #3319. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: a missing occurredAt silently becomes 0001-01-01" (#3319).

**Governing decisions**: spec 006 FR-003 and FR-014 (`occurredAt` is required; a message missing it is rejected, HTTP 400 or MQTT
`dead_letters` row), constitution §VIII (rejected deliveries are dead-lettered, audit-only, never fanned out), spec 173 (the sibling
defect for an absent `payload`, which deferred this one explicitly), spec 512 (the parse-failure road a rejected MQTT delivery takes),
ADR-0036 (smallest change; validate at trust boundaries), ADR-0141 (nullable is native at the wire in Infrastructure and Api), ADR-0105
(parse and deserialisation failures keep throwing `ArgumentException`; `Ensure` is not the tool), ADR-0047 and ADR-0089 (the
`EVENT_INVALID_INPUT` problem shape), ADR-0142 (idempotency: a refused request reserves no key), ADR-0038/0046/0066 (value objects,
untouched here), ADR-0139 and ADR-0144 (red first), ADR-0052/0053/0054 (xUnit, Shouldly, sentence-style names, hand-written builders),
ADR-0103 (no integration test is needed; see A5).

**New ADR needed**: **No.** Spec 006 FR-014 already requires the rejection. The fix applies it at both doors with a pattern the house
already uses for a required wire field (`src/Automation/Api/RulesEndpoints.Actions.cs:23-38`: a nullable request member,
`?? throw new ArgumentException("X is required …")`). No domain invariant, contract, schema or dead-letter meaning changes. A lower
bound on `occurredAt` *would* be a decision, and it is left out of this slice on purpose (*Out of scope*, follow-up F1).

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The MQTT subscriber's parse is where that leg starts, and
`POST /events/manual` feeds the same leg. Each delivery and each request gains one `HasValue` test on a field it already reads. A
well-formed delivery takes the same path otherwise. A delivery that lacks `occurredAt` now leaves the leg at the parse (dead-lettered)
instead of entering it, and it was never a valid input to it. No figure moves, nothing is re-measured, and the §IV table is not amended.

## The issue's premises, checked (`develop` at `6f3417b2`, rebased to `83590b35`; by reading, plus two local probes)

| # | Claim | Verdict | Evidence |
|---|---|---|---|
| 1 | `occurredAt` is a non-nullable `DateTimeOffset` on both ingest payloads | **True** | `MqttIngressPayload.cs:15`, `IngestManualEventRequest.cs:12` |
| 2 | System.Text.Json fills a missing field with `default` | **True, measured** | Probe against the exact record shapes, default options and `JsonSerializerOptions.Web`: a body without `occurredAt` deserialises to `0001-01-01T00:00:00.0000000+00:00`. No `RespectRequiredConstructorParameters`, `RespectNullableAnnotations` or `[JsonRequired]` exists anywhere in `src` or `tests`. |
| 2a | *(found)* An explicit `"occurredAt": null` is different: it is already refused | **True, measured** | The same probe throws `JsonException: The JSON value could not be converted to System.DateTimeOffset. Path: $.occurredAt`. MQTT dead-letters it as `envelope parse failed: …`. HTTP fails binding, so it never reaches the handler's `EVENT_INVALID_INPUT` branch. |
| 3 | Only future skew is checked | **True** | `Event.cs:58` (`occurredAt.Value > now + MaximumFutureSkew`) is the only temporal check. `OccurredAt.From` normalises to UTC and validates nothing. Both command handlers translate only `OccurredAtTooFarInFuture` (`IngestEventCommandHandler.cs:107`, `IngestEventBatchCommandHandler.cs:217`). |
| 4 | The event is stored and published with year 1 | **True** | The `events` row's `occurred_at` is `0001-01-01T00:00:00Z` (`EventConfiguration.cs:70-72`). The table is list-partitioned by fab and range-partitioned on `ingested_at`, not `occurred_at` (`FabPartitionProvisioner.cs:82-84`), so the insert succeeds. `FabEventIngestedV1.OccurredAt` and its `EventMetadata.OccurredAt` carry the same value (`EventIngestedDomainEventHandler.cs:55-57`). |
| 5 | "The kiosk ages labels by `occurredAt` (ADR-0129), so it sees a 2000-year-old event" | **False as stated** | ADR-0129 ages a label by *its tile's measured frame age*, and the realtime message is `{ overlay, resolvedText, version }`, which carries no timestamp (ADR-0129, *Context* and decision 2). Nothing in `apps/kiosk-web` or `apps/shared` reads `occurredAt` except the audit API client. The defect is real; the cited consequence is not. |
| 5a | *(found)* What the year-1 value actually reaches | **By reading** | `GET /events` sorts and filters on `occurred_at` (`ListEventsQueryHandler.cs:133-138`), so the event sorts as the oldest ever and falls outside every `occurredAfter` window. `IntegrationEventAuditHandler.cs:67` files the audit row at year 1 in `audit_events`, a TimescaleDB hypertable partitioned on `occurred_at` (`InitialAuditObservability.cs:76`), where the retention pass works chunk by chunk on that column. Automation does not read `OccurredAt`. |
| 6 | Other required fields with the same defect, in the same two payloads | **None** | Every field was traced. MQTT `eventId` absent becomes `Guid.Empty`, which `EventIdentifier.From` refuses (`Ensure…IsNotEmpty`). `kind` absent (both payloads) and `deviceId` absent (HTTP) become `null`, which `Kind.From` and `DeviceIdentifier.From` refuse (`IsNotNullOrWhiteSpace`). `payload` absent (both) is `JsonValueKind.Undefined`, which `Payload.From(JsonElement)` refuses since spec 173. Each refusal is an `ArgumentException` inside the existing catches. Only `occurredAt` is accepted silently. |
| 7 | *(checked)* The webhook payload | **Not the defect** | `IngestWebhookEventRequest.OccurredAt` is already `DateTimeOffset?` and defaults to the clock when absent (`EventsEndpoints.Writes.cs:247`, `body.OccurredAt ?? clock.UtcNow`). Spec 365's characterisation row pins it ("the clock's time when occurredAt is absent"); spec 006 FR-010 does not mention `occurredAt`. It is out of scope. |

**Precedent**: spec 173 found this case while fixing the absent `payload` and wrote: "`OccurredAt.From` accepting
`DateTimeOffset.MinValue` for an absent `occurredAt` … deliberately not decided here. File it separately." This is that issue.

## User Scenarios & Testing

### User Story 1 - An MQTT delivery without `occurredAt` is dead-lettered, not stored (Priority: P1)

An operator investigating a misbehaving PLC gateway finds the deliveries it sent without an `occurredAt` in the dead-letter list, each
with a reason that names `occurredAt`. None of them was stored as an event or fanned out, and each was released, so the broker does not
send it again.

**Why this priority**: the MQTT path is the 24/7 machine path. Today it stores and publishes a wrong fact with no trace that anything
was wrong. It can ship alone.

**Independent test**: drive `MqttSubscriberHostedService.TryParseEnvelope` with a body lacking `occurredAt` and observe a refusal whose
reason names it. Phase 5 then observes the dead-letter row and the release on the stack.

**Acceptance scenarios**:

```gherkin
Scenario: happy — a well-formed delivery is unaffected
  Given an MQTT delivery on fab/{fab}/plc/{device} carrying eventId, kind, occurredAt and payload
  When the subscriber parses it
  Then it becomes an envelope whose occurredAt is the value sent
  # Characterisation: existing, passes unmodified before and after.

Scenario: conflict — occurredAt is absent and every other field is valid
  Given an MQTT delivery on a well-formed topic whose JSON omits "occurredAt"
  When the subscriber receives it
  Then it is refused with the reason "envelope rejected: occurredAt is required and was absent or null."
  And exactly one dead_letters row is written for it, reason ParseFailure, attributed to the topic's fab
  And the delivery is acknowledged
  And no events row is written and no FabEventIngestedV1 is published for it
  # Today: stored and published with occurredAt 0001-01-01T00:00:00Z.

Scenario: bad-request — occurredAt is present but null
  Given an MQTT delivery whose JSON carries "occurredAt": null
  When the subscriber parses it
  Then it is refused with a reason that names occurredAt
  # Refused today too, by the JSON reader. Pinned so making the field nullable does not open it.

Scenario: bad-request — the delivery is wrong in two ways
  Given an MQTT delivery whose JSON omits both "payload" and "occurredAt"
  When the subscriber parses it
  Then the reason names the missing payload
  # The existing precedence (payload, then eventId, then kind, then occurredAt) holds.

Scenario: auth — only an authenticated publisher reaches the subscriber
  Given a client without a Keycloak-minted JWT
  When it publishes to fab/#
  Then the broker refuses it and nothing reaches the subscriber
  # Existing (ADR-0100). No new assertion.
```

### User Story 2 - A manual ingest without `occurredAt` is refused with 400 (Priority: P2)

An operator posting an event by hand without `occurredAt` gets `400 EVENT_INVALID_INPUT` naming the field, the same answer the endpoint
gives for a bad `deviceId`, `kind` or a missing `payload`. Nothing is stored and no idempotency key is reserved.

**Why this priority**: humans and webhook-sourced callers can read a 400 and correct it; the endpoint is lower-volume than MQTT. It ships
in the same change because the defect is one shape at two sites.

**Independent test**: drive `POST /events/manual` through `EventIngestionEndpointHost` (in-process, no Docker) with a body lacking
`occurredAt`.

**Acceptance scenarios**:

```gherkin
Scenario: happy — a complete body is accepted
  Given an authenticated operator on a provisioned fab
  When POST /events/manual carries deviceId, kind, occurredAt and payload
  Then the response is 201 Created and the stored event carries the occurredAt sent
  # Characterisation: existing, passes unmodified.

Scenario: conflict — a keyed request without occurredAt reserves no key
  Given an authenticated operator on a provisioned fab
  When POST /events/manual carries an Idempotency-Key and a body with no "occurredAt"
  Then the response is 400 EVENT_INVALID_INPUT
  And the idempotency store is never consulted
  And no event is stored
  # A corrected retry under the same key is therefore a first request, not a 422 mismatch.
  # Today: 201, the key is reserved and completed, the event is stored at year 1.

Scenario: bad-request — occurredAt is absent
  Given an authenticated operator on a provisioned fab
  When POST /events/manual carries a body with no "occurredAt"
  Then the response is 400
  And the problem title is EVENT_INVALID_INPUT
  And the detail is "occurredAt is required and was absent or null."
  And no event is stored
  # Today: 201.

Scenario: bad-request — occurredAt is null
  When POST /events/manual carries "occurredAt": null
  Then the response is the same 400 EVENT_INVALID_INPUT with the same detail
  # Today: a binding failure before the handler, not EVENT_INVALID_INPUT.

Scenario: bad-request — an earlier field is also wrong
  When POST /events/manual carries a lowercase "kind" and no "occurredAt"
  Then the response is 400 EVENT_INVALID_INPUT with the kind message
  # Existing characterisation (device, then kind, then occurredAt, then payload). Passes unmodified.

Scenario: auth — refusals that precede the body still precede it
  Given no bearer token, or a caller holding no fab, or a fab without storage
  When POST /events/manual carries a body with no "occurredAt"
  Then the answer is 401, the fab refusal, or 503 respectively, exactly as today
  # Existing characterisation and AnonymousIngestIsRefusedTests. The new check must sit in the envelope parse, after admission.
```

### Edge Cases

- **`"occurredAt": "yesterday"`** (not a date): still a JSON parse failure. MQTT dead-letters it as `envelope parse failed: …`
  (unchanged). HTTP answers the framework's binding refusal, `REQUEST_INVALID` through `BadHttpRequestExceptionHandler`, as it does for
  every typed field on every endpoint (unchanged, *Out of scope*).
- **`"occurredAt": "0001-01-01T00:00:00Z"`** sent explicitly: still accepted. There is no lower bound (premise 3). Follow-up F1.
- **A keyed manual request without `occurredAt` that was accepted before this deploy**: its replay is now refused 400 at the parse,
  before the store is consulted, so the caller gets 400 instead of the first event's 201. The year-1 event it created stays stored. No
  production deployment exists, so this is a development-only case (A4).
- **Fingerprints of every request that carries `occurredAt` are unchanged.** Measured: `DateTimeOffset?` holding a value serialises
  byte-identically to `DateTimeOffset` under the fingerprint's frozen options
  (`{"DeviceId":"press-4","Kind":"DoorOpened","OccurredAt":"2026-10-15T07:59:00+00:00","Payload":{"a":1}}` for both). No in-flight key is
  re-fingerprinted by the type change (ADR-0142).

## Requirements

### Functional Requirements

- **FR-001** An MQTT delivery whose JSON has no `occurredAt`, or has `"occurredAt": null`, is refused at parse with the reason
  `envelope rejected: occurredAt is required and was absent or null.` It takes the existing parse-failure road: one `dead_letters` row,
  reason `ParseFailure`, attributed to the topic's fab, then released (spec 512). It is never written to the ingest channel.
- **FR-002** `POST /events/manual` whose body has no `occurredAt`, or has `"occurredAt": null`, answers `400` with the problem title
  `EVENT_INVALID_INPUT` and the detail `occurredAt is required and was absent or null.`, through the endpoint's existing
  `catch (ArgumentException)` (`EventsEndpoints.Writes.cs:54-59`).
- **FR-003** The refusal sits where each path already judges its envelope fields, and nowhere earlier. MQTT: after `payload`, `eventId`
  and `kind`. HTTP: after admission (key, revoked caller, fab, storage readiness) and after `deviceId` and `kind`, before `payload`. In
  particular the idempotency store is never consulted for a refused request.
- **FR-004** Nothing else changes. A delivery or request that carries a valid `occurredAt` behaves exactly as today. The webhook path,
  the domain `OccurredAt` value object, `Event.Ingest`, `FabEventIngestedV1`, the database schema and the dead-letter model are untouched.

### Key Entities

No entity, value object or invariant changes. The two wire shapes change one member's type each: `MqttIngressPayload.OccurredAt` and
`IngestManualEventRequest.OccurredAt` become `DateTimeOffset?`. Constitution §II binds the domain model, not these (ADR-0141's scope).

## Success Criteria

- **SC-001** The red tests (plan *Tests*, R1-R4) are each observed failing on the commit that adds them, for the cause stated per test,
  and the verbatim output is quoted in the PR. A compile error is not the red.
- **SC-002** R1-R4 pass after the fix.
- **SC-003** The guards (plan *Tests*, G1-G2, and the four existing files listed there) pass on the red commit and after the fix,
  **unmodified**. An assertion that has to be edited means the behaviour moved: stop and report.
- **SC-004** The reason and the detail name `occurredAt` in the exact words of FR-001 and FR-002.
- **SC-005** The diff under `src/` touches exactly four files (plan *Where the change lives*).
- **SC-006** Phase 5 observes on the stack: one MQTT delivery without `occurredAt` produces one `dead_letters` row whose `error` names
  `occurredAt` and no `events` row, and `POST /events/manual` without `occurredAt` answers `400 EVENT_INVALID_INPUT`.

## Assumptions (marked; decided rather than asked)

- **A1 — No legitimate producer omits `occurredAt` today.** The scenario simulator always sends it (`MqttSampleMapper.cs:64`, a
  non-nullable member). Every integration and e2e test that posts a manual event sends it. No frontend posts manual events. If a real
  gateway does omit it, its deliveries move from "stored at year 1" to "dead-lettered", which is what spec 006 FR-014 has said since
  spec 006. That is the intent, not a regression.
- **A2 — 400, not 422.** Spec 006 FR-014 says HTTP 400, and the endpoint answers every other invalid field with
  `400 EVENT_INVALID_INPUT`. Spec 173 chose the same for an absent `payload`. The brief allowed either.
- **A3 — An explicit `null` is treated as absent.** Both mean "no `occurredAt`". Today `null` is already refused but by a different
  road; after the fix both cases share the reason, the status and the shape. The only visible change for `null` is the MQTT reason text
  and the HTTP problem title, from the framework's binding refusal to `EVENT_INVALID_INPUT`.
- **A4 — No data repair.** No production deployment exists (ADR-0118), so year-1 rows can exist only in development databases, where
  they are inert. Nothing in this slice repairs them.
- **A5 — No integration test.** The road from a refused parse to the dead letter and the release is one unconditional branch
  (`MqttSubscriberHostedService.cs:143`: `if (result.Envelope is null)` goes to `CaptureDeadLetterAsync`), and it is already covered at
  every level: `MqttSubscriberAcknowledgementTests` and `ParseFailureRecorderTests` (spec 512) on the unit level,
  `MissingPayloadIsDeadLetteredIntegrationTests` (spec 173) on the stack. The new behaviour is the refusal itself, which the parse-level
  and endpoint-level tests observe. Phase 5 observes the whole path on the stack once (SC-006). So no `tests/Integration.Tests` class and
  no shard-filter line.

## Out of scope

- **A lower bound on `occurredAt`.** An explicit year-1 or any absurd past value is still accepted. How far back a buffered gateway may
  legitimately backfill is a policy decision (spec 006 FR-014 says "invalid" without defining it). Follow-up F1, needs a human.
- **The issue's kiosk consequence** (premise 5). Nothing to fix; recorded so the next reader does not chase it.
- **A non-date `occurredAt` string on HTTP** answering `REQUEST_INVALID` rather than `EVENT_INVALID_INPUT`. Pre-existing, and true of
  every typed field on every minimal-API endpoint.
- **The webhook path** (premise 7), the domain `OccurredAt` value object, `Event.Ingest`, `Shared.Contracts`, migrations,
  `.specify/memory/constitution.md` and `docs/adr/`.
- **`docs/design/scenario-simulator-m2.md`**, which describes the wire field as `occurredAt:DateTimeOffset`. It is still accurate as a
  description of what a producer must send.
