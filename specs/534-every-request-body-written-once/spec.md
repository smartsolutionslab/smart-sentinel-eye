# Spec 534: Integration tests write every request body once, typed, and show it unchanged

**Feature Branch**: `test/534-integration-request-builders` (cut from `develop` at `0258714e`, nothing stacked)

**Created**: 2026-12-18

**Status**: Phase 1 approved on 2026-12-19, with the merge rule decided at the same time (§12, Q5). Phase 2 approved on
2026-12-19: [plan.md](./plan.md) as written, ADR-0195 Accepted, and the plan's Q1-Q3 answered as recommended. Phase 3 approved on
2026-12-19: [tasks.md](./tasks.md), the consolidation rule (§5.2), the tasks.md dispatch order for S1 and S2, and a
CLAUDE.md pointer to ADR-0195 §7. Judgement calls are marked **[J1]**-**[J9]**, assumptions **[ASSUMPTION]**.

**Input**: "Refactor the unit, integration and e2e tests, and build helpers for test data." The human decided at the start:
this spec covers **`tests/Integration.Tests` only**; Domain/Application builders, e2e helpers and frontend fixtures each get
their own spec later. After gates 1-3 the slices run in the **autonomous lane** (ADR-0144).

**Lane for this document**: supervised (ADR-0037). The slices: US0 supervised, the rest in the autonomous lane (§0).

**Phase 4a colour**, declared per story:
- **US1-US4: characterisation.** Test code is the code under change, so "the covering tests pass unmodified" cannot hold
  literally. §5 defines the evidence that replaces it.
- **US0 (the request recorder) and US5 (the guard): red.** Both add behaviour that does not exist today: a log that gets
  written, and a build that fails.

**Governing decisions**:
- **ADR-0054** (hand-written fluent builders, no AutoFixture). It already decides that "each … **request DTO** gets a
  hand-written fluent builder in the test project under `Builders/`". This spec applies that decision to Integration.Tests,
  where it has never been applied: there is no `Builders/` directory in the project, and six Domain test projects have one.
- **ADR-0103** (integration tests boot the real AppHost through `AspireFixture`; no Testcontainers). Nothing here changes how
  the stack boots.
- **ADR-0052** (xUnit, Shouldly, Moq) and **ADR-0053** (sentence-style test names). No test is renamed (FR-006).
- **ADR-0036** (smallest change). A refactor changes shape, not behaviour. The one drift this spec found is recorded as a
  follow-up, not fixed here (§2.5).
- **ADR-0142** (`Idempotency-Key`) and spec 302's fingerprint (`src/ServiceDefaults/Idempotency/IdempotencyFingerprint.cs:16-33`).
  These bind the edge cases in §6.2.
- **ADR-0113** (two-layer optimistic concurrency, `If-Match`). Binds §6.3.
- **ADR-0139 / ADR-0144** (two colours of phase 4a; the lane may not weaken a gate or write an ADR). **ADR-0109** (disjoint
  files, contention files; §8).
- **Precedent, reused rather than reinvented**: specs 137 (#2182) and 227 (#2294) were integration-test dedupe refactors. Their
  evidence was the CI trx at both ends, an assertion-invariance hash (`specs/227-one-copy-of-the-failure-diagnosis/assertions.sh`),
  and a test-name inventory. ADR-0162 §6 states the same evidence for e2e. §5 adds one element that neither needed: proof that
  the **request bodies** did not move.

**New ADR needed**: **yes, and the autonomous lane cannot start without it** (Q4, §0). It is **ADR-0195**, Accepted at the
Phase 2 gate. ADR-0054 covers the builders. Nothing
covers where an integration **setup helper** lives, when to extract one, or what it may assert. ADR-0162 decides exactly that
for e2e. The lane will apply such rules about a dozen times without supervision and may not write an ADR itself (ADR-0144).

**Latency budget (constitution §IV): N/A for all six legs.** No file under `src/`, `apps/` or `deploy/` changes. 14 integration
files time something and also send a request body (§6.5). FR-004 keeps their measured windows exactly as they are. The request
recorder (US0) runs inside the test process, on the client side, and does no I/O on a request's path (FR-013).

## 0. Prerequisites of the autonomous lane

Three conditions gate the lane. Each one applies at a different point.

1. **Before any slice gets `agent:ready`, the ADR (Q4) is Accepted.** It is the integration-test counterpart of ADR-0162.
   It is written in the supervised lane at Phase 2, before `plan.md` is approved; this spec does not write it. Its scope:
   - body types are test-local wire records under `Builders/<Context>/` (Q1), and setup helpers extend `Fixtures/*Requests`;
   - a setup helper is extracted when a second caller appears in a different file;
   - a shared helper asserts only what every copy it replaces asserted;
   - a test refactor in Integration.Tests carries the evidence in §5, request-log comparison included (Q2);
   - the end state is held by the ratchet guard (Q3).

   The lane may not write an ADR (ADR-0144). A slice that hits a case the ADR does not decide is blocked, not improvised.
2. **Before any slice after US0 gets `agent:ready`, US0 is merged and its post-merge control is clean.** Every later slice's
   base must already record requests. Without that there is no base log to compare against (§5.5). US0 itself runs in the
   supervised lane and never carries `agent:ready` (gate 2).
3. **The lane checks the comparison itself** (decided on 2026-12-19, §12 Q5). For every slice of US1-US4:
   - after the slice's `verdict` is green, the orchestrator runs the comparison program on the parent's run and the slice's
     run;
   - the slice merges only if the comparison is clean;
   - otherwise the slice gets `agent:blocked`, with the comparison's output on its issue.

   The lane's brief (`.claude/commands/next-issue.md` §7) merges on green today. It must carry this rule before the first such
   slice is enrolled (plan, *The merge condition*).

---

## 1. How this was measured

All figures are taken from `0258714e`, by reading only. Docker is down on this machine, so no test was run and the stack was
not booted. No `dotnet build` was run either.
- **A local build is possible.** `~/.dotnet` holds SDK `10.0.405`, which satisfies `global.json`'s `10.0.401` with
  `latestPatch` (`export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet`; checked with `~/.dotnet/dotnet --list-sdks`).
  The first draft of this spec missed that SDK and said a build was impossible.
- The build was skipped because the data volume had 1.7 GiB free at this revision, under the 5 GB floor the brief set.
- One fact was checked by reflection, using that SDK's `dotnet fsi`, which builds nothing. xUnit 2.9.3's
  `BeforeAfterTestAttribute` is valid on `Assembly, Class, Method`, and US0 relies on that.

- **Grep-level figures** (reproducible with `grep -E`):
  - **287 `.cs` files**, 66,075 lines.
  - **338 `*AsJsonAsync` calls in 136 files**: 328 `PostAsJsonAsync`, 9 `PutAsJsonAsync`, 1 `PatchAsJsonAsync`.
  - 63 `JsonContent.Create` calls in 43 files. 1,198 `[Fact]`/`[Theory]` attributes.
- **Everything else** comes from a throwaway Roslyn syntax walk over the 287 files. It is not committed, and the plan
  re-runs or replaces it to re-measure the success criteria.
  - It found every `AnonymousObjectCreationExpression`, every `*AsJsonAsync`/`JsonContent.Create`/`StringContent` body, and
    every helper that builds or sends one.
  - It attributed each body to its endpoint by URL template, falling back to the shape where the body sits in a helper.
  - Each figure below is a count of syntax nodes, not of lines.

**Corrections to the brief's starting numbers.** The 287 files and the 338 calls in 136 files are confirmed.
- "320 anonymous `new { … }` in 117 files" counts only `new {` on one line. 118 lines end with a bare `new` and open the
  brace on the next line. That is this suite's prevailing style, for example `Fixtures/LayoutRequests.cs:46-52`.
- The syntax count is **526 anonymous objects in 158 files**. Of those, **400 are top-level**, meaning not nested inside
  another anonymous object.

## 2. The problem, as measured

### 2.1 What the 400 top-level anonymous objects are

| Use | Count | Files |
|---|---|---|
| HTTP request body to one of **our** services | **359** | 136 |
| HTTP request body to Keycloak's admin API or MediaMTX's control API (third-party wire shapes) | 24 | 14 |
| MQTT event payload serialised by hand | 13 | 12 |
| Other: a stub's response, a JWKS document, a SignalR fake, a JSON comparison | 4 | 4 |

There are also **11 hand-written JSON strings** sent as bodies to our services:
- 9 `PATCH /cameras/{id}` bodies, for example `CameraCatalog/CameraAddressAuditIntegrationTests.cs:147` and
  `StreamDistribution/RepointStreamIntegrationTests.cs:146`;
- 2 in `Identity/AbsentDeviceIdentifierIsRefusedIntegrationTests.cs:68`, `:83`.

The **359** cover **all 24** body-bearing endpoints our services map, in **61 distinct (endpoint, shape) pairs**.
- 159 are built inline in a test method.
- About 200 sit in helpers: **218 non-test methods in 123 files** build or send a body.

### 2.2 Duplication by context and endpoint

| Context | Endpoint | Bodies | Files | Shapes | Test folders that hold them |
|---|---|---|---|---|---|
| CameraCatalog | `POST /cameras` | 44 | 37 | 1 | CameraCatalog 23, StreamDistribution 13, AuditObservability 3, Fixtures 3, LayoutComposition 1, ServiceDefaults 1 |
| CameraCatalog | `PATCH /cameras/{id}` | 4 + 9 raw strings | 1 + 7 | 2 | CameraCatalog, StreamDistribution |
| LayoutComposition | `POST /layouts` | 44 | 23 | 9 | LayoutComposition 34, OverlayDesigner 4, SystemVariables 3, ServiceDefaults 2, Automation 1 |
| LayoutComposition | `PATCH /layouts/{id}/revisions/{n}` | 6 | 5 | 3 | LayoutComposition |
| LayoutComposition | `POST /walls`, `PUT …/scenes`, `POST …/switch` | 5, 1, 16 | 4, 1, 2 | 2, 1, 2 | LayoutComposition, Automation, ServiceDefaults |
| OverlayDesigner | `POST /overlays` | 50 | 14 | 8 | OverlayDesigner 44, ServiceDefaults 2, Fixtures, Identity, LayoutComposition, SystemVariables |
| OverlayDesigner | `PATCH /overlays/{id}/revisions/{n}` | 16 | 2 | 6 | OverlayDesigner |
| SystemVariables | `POST /system-variables` | 23 | 19 | 3 | SystemVariables 15, Automation 5, AuditObservability 2, ServiceDefaults 1 |
| SystemVariables | `PUT /system-variables/{name}/value` | 7 | 4 | 1 | SystemVariables, AuditObservability, Fixtures |
| Automation | `POST /rules`, `POST /rules/{name}/dry-run` | 15, 2 | 11, 2 | 2, 1 | Automation 15, Identity 1, ServiceDefaults 1 |
| EventIngestion | `POST /events/manual` | 29 | 18 | 6 | EventIngestion 18, Automation 10, Identity 1 |
| EventIngestion | `POST /webhook-integrations` | 25 | 15 | 1 | EventIngestion 20, Identity 4, Fixtures 1 |
| EventIngestion | `POST /events/webhook/{name}`, `/event-types`, `/event-sources`, `PUT …/mode` | 6, 6, 2, 1 | 6, 2, 1, 1 | 3, 1, 1, 1 | EventIngestion |
| Identity | `POST /devices/register` | 16 | 13 | 2 | Identity |
| Identity | `POST /webhook-integrations/{name}/rotate` | 15 | 11 | 1 | Identity 14, EventIngestion 1 |
| Identity | `POST /kiosks/enroll` | 7 | 7 | 1 | Identity 5, Automation 1, LayoutComposition 1 |
| StreamDistribution | `POST /streams/authorize`, `/streams/kiosk-latency` | 18, 1 | 6, 1 | 3, 1 | StreamDistribution 15, Identity 2, ApiGateway 1 |

Some shapes recur almost unchanged:
- The single-tile layout `{name, grid:{rows,cols}, tiles:[{cameraIdentifier, overlayIdentifier, row, col}]}` is written
  **28 times**.
- `{name, rtspUrl}` is written **44 times**.
- `{name, defaultKind}` is written **25 times**.
- The text label `{kind:"Text", color:"#9F9F9FD9", text, normalizedX:0.5, normalizedY:0.05, normalizedWidth:0.3,
  normalizedHeight:0.08, fontSizePx:48}` exists as a private `SampleLabelBody()` in **six files**. Four of them are
  byte-identical: `OverlayDesigner/OverlayBindingIntegrationTests.cs:24`, `OverlayLifecycleIntegrationTests.cs:25`,
  `OverlayNameUniquenessIntegrationTests.cs:283` and `OverlayPushIntegrationTests.cs:56`. Two are parameterised or differ in
  the text: `OverlayRevisionLifecycleIntegrationTests.cs:23` and
  `ServiceDefaults/IdempotencyKeyReuseAcrossContextsIntegrationTests.cs:229`.
- Two more copies differ in member order or geometry parameters (`OverlayElementValidationIntegrationTests.cs:33`,
  `OverlayGeometryValidationIntegrationTests.cs:52`), and a ninth sits inline in `Fixtures/OverlayRequests.cs:73-83`.

### 2.3 The same multi-step setup, built inline

| Setup | Shared helper today | Private copies (declaration) | Inline reach |
|---|---|---|---|
| Register a camera | `LayoutRequests.RegisterCameraAsync` (`Fixtures/LayoutRequests.cs:38-56`): 53 calls in 22 files | **25**: 13 `RegisterAsync` in `CameraCatalog/` (e.g. `GetCameraIntegrationTests.cs:122`), 8 in `StreamDistribution/` (e.g. `ListStreamsIntegrationTests.cs:71`), `RegisterCameraAsync` ×3 (`AuditObservability/NeutralFabRetentionRowIntegrationTests.cs:206`, `UnresolvedFabAuditRowIntegrationTests.cs:393`, `LayoutComposition/LayoutFabScopingIntegrationTests.cs:234`), `RegisterCameraInMunichAsync` (`StreamDistribution/WhepAuthIntegrationTests.cs:210`) | 58 files register a camera |
| Register a camera, create a one-tile layout, publish revision 1 | none | **4 `PublishedLayoutAsync`**: `Automation/RuleSwitchesAWallIntegrationTests.cs:410` (headed "mirrors WallEndpointsTests", `:408`), `LayoutComposition/WallEndpointsTests.cs:449`, `LayoutComposition/WallNameCaseInsensitivityIntegrationTests.cs:40`, `ServiceDefaults/IdempotencyKeyReuseAcrossContextsIntegrationTests.cs:242`; plus `CreateAndPublishAsync` (`LayoutComposition/EditRevisionIntegrationTests.cs:92`) | 19 files do all three steps; layout publish via `LayoutRequests.PostAsync(…"publish")` 25× in 15 files |
| One-tile layout body | none | `SingleTileBody` ×2 (`EditRevisionIntegrationTests.cs:104`, `LayoutLifecycleIntegrationTests.cs:301`), `Body(name, camera)` ×2 (`LayoutFabScopingIntegrationTests.cs:288`, `LayoutNameUniquenessIntegrationTests.cs:271`) | 28 bodies |
| Create and publish a one-label overlay | `OverlayRequests.PublishWithLabelAsync` (`Fixtures/OverlayRequests.cs:65-92`): 6 calls in 5 files | `CreatePublishedOverlayAsync` (`LayoutComposition/OverlayFrameFabScopingIntegrationTests.cs:150`), and the `SampleLabelBody` family above | 18 files create an overlay |
| Create a wall | none | `CreateWallAsync` ×3 (`Automation/RuleSwitchesAWallIntegrationTests.cs:440`, `LayoutComposition/WallEndpointsTests.cs:525`, `WallNameCaseInsensitivityIntegrationTests.cs:63`) | 4 files |
| Define a variable | none (`VariableRequests` sets and archives only) | `DefineVariableAsync` ×5 (`Automation/AcceptToDecideLatencyTests.cs:589`, `EventReachesItsEffectsTests.cs:287`, `FirstEventSplitTests.cs:131`, `FirstPublishPerTypeTests.cs:207`, `RuleSwitchesAWallIntegrationTests.cs:591`), `DefineAsync` ×3, `DefineNumberAsync` ×2 | 22 files |
| Enrol a kiosk / register a device | none | `EnrollKioskAsync` ×8 (Identity 6, Automation 1, LayoutComposition 1), `RegisterDeviceAsync` ×10 (Identity) | |
| Ingest a manual event | none | `IngestManualAsync` ×5, `Body(kind)` ×3 (`EventIngestion/EventFabScopingIntegrationTests.cs:155`, `FabStorageRefusalIntegrationTests.cs:232`, `ManualIngestFabScopingIntegrationTests.cs:158`) | |
| Publish an MQTT event | `PlantFloor.Payload` (`Fixtures/PlantFloor.cs:40-46`) | **12** hand-serialised `{eventId, kind, occurredAt, payload}` in 11 files (e.g. `EventIngestion/OutageRecoveryIntegrationTests.cs:251`). `PlantFloor.cs:20-25` recorded "five … near-verbatim copies" and deferred them; there are now twelve. | |

**The copies do not all check the same thing. This is the finding that shapes §5 most.**
- Of the 25 private camera-registration copies, **18 assert `StatusCode.ShouldBe(HttpStatusCode.Created)`** (e.g.
  `GetCameraIntegrationTests.cs:130`).
- **6 call `EnsureSuccessStatusCode()`**, which accepts any 2xx (e.g. `ListCamerasIntegrationTests.cs:80`). The shared
  `LayoutRequests.RegisterCameraAsync` does the same (`:53`).
- One returns the response unasserted.

Folding all 25 into the shared helper would **loosen** 18 assertions. Folding them into a `Created`-asserting helper would
**tighten** 7. Both would move behaviour.

The four `PublishedLayoutAsync` copies, by contrast, check identically: two `EnsureSuccessStatusCode()` each. They differ only
in the layout-name prefix (`"W296-"`, `"W-"`, `"W302-"`) and in whether `fab` is a parameter.

### 2.4 Contexts with no request helper

The four `Fixtures/*Requests` classes are **`If-Match` senders**, not body builders. Their stated purpose is the precondition
(`LayoutRequests.cs:5-16`, `OverlayRequests.cs:5-17`, `RuleRequests.cs:5-16`, `VariableRequests.cs:5-16`).
- Only three of their methods build a body: `LayoutRequests.RegisterCameraAsync`, `OverlayRequests.PublishWithLabelAsync`
  and `VariableRequests.SetValueAsync`.
- Both PATCH helpers take `object body` (`LayoutRequests.cs:76-86`, `OverlayRequests.cs:45-53`), so 16 bodies go through an
  untyped parameter.
- EventIngestion has two folder-local helpers: `EventIngestion/EventSourceModeApi.cs` and `EventTypeRegistryApi.cs`.

| Context | Shared helper for bodies or setup |
|---|---|
| CameraCatalog | **none**. Registration lives in `LayoutRequests`. The PATCH body has no helper. |
| LayoutComposition | layouts: version/`If-Match` only. walls: **none**. |
| OverlayDesigner | one (`PublishWithLabelAsync`) |
| SystemVariables | set value and archive. Define: **none**. |
| Automation | publish and archive. Create: **none**. |
| EventIngestion | event types and source modes (folder-local). Manual events, webhook events, webhook integrations: **none**. |
| Identity | **none** (devices, kiosks, rotation) |
| StreamDistribution | **none** (`/streams/authorize`, `/streams/kiosk-latency`) |
| AuditObservability | N/A: it maps no write endpoint |

### 2.5 Contract-drift risk: a hand-typed name the server silently ignores

- **The server ignores unknown members.**
  - No `UnmappedMemberHandling` is configured anywhere under `src/`.
  - Minimal APIs bind with ASP.NET's web defaults: camelCase, case-insensitive, unknown members skipped.
  - So a misspelled **required** member fails loudly: its binding is missing, and the endpoint answers 400.
  - A misspelled **optional** member binds `null` or its default, and nothing fails.
- **Exposure**: **133 bodies in 72 files** set at least one optional member. Examples:
  - a tile's `overlayIdentifier`, `rowSpan` or `colSpan` (defaults at `src/LayoutComposition/Api/Requests/CreateLayoutRequest.cs`);
  - a label's `text` and `fontSizePx`;
  - a variable's `initialValue`, `truthyLabel` and `falsyLabel`;
  - the seven optional members of a rule;
  - a switch's `layout`.
- **A live instance**: `EventIngestion/AnonymousIngestIsRefusedTests.cs:55-62` sends `source = "operator"`.
  `IngestManualEventRequest` has never declared `source`: not in its first version (`b017f547`), and not today.
  - It is harmless where it sits. The caller is anonymous, and the test asserts 401 before binding.
  - It shows the mechanism: nothing noticed for the life of the file.
  - It is **not fixed here**. Removing the member changes the bytes the test sends, so it is a separate, behaviour-changing
    test edit (ADR-0036; CLAUDE.md "a refactor that is also a bug fix is two issues"). → follow-up **F1**.
- **The 9 hand-written PATCH strings interpolate values without escaping** (e.g. `$"{{\"rtspUrl\":\"{rtspUrl}\"}}"`). A value
  containing `"` or `\` would produce malformed JSON.

### 2.6 `Shared.Contracts` DTOs, and why the tests do not use them

- **There are none to use.** `src/Shared.Contracts/` holds integration events, plus one cross-context HTTP **response** DTO
  (`Identity/RevokedClientsResponse.cs`, consumed by `ServiceDefaults/Revocation/HttpRevokedClientSource.cs`).
- **The request DTOs live in each context's `Api/Requests/`**: 23 files across 7 contexts, plus two records inline in
  `src/StreamDistribution/Api/StreamEndpoints.cs:143`, `:472`.
- No second .NET context calls those endpoints, so nothing ever moved them. The browser clients declare the same wire shapes
  again in TypeScript (e.g. `apps/shared/src/api/cameras.api.ts:32`, `rtspUrl: string`).
- CLAUDE.md's *What lives where* says `Shared.Contracts` holds "RabbitMQ messages + HTTP DTOs (versioned)" (`CLAUDE.md:282`).
  That holds for the one response DTO only. → follow-up **F2** (documentation).

Why the integration tests do not use the `Api/Requests` DTOs today:

1. **They cannot reach them.** `SmartSentinelEye.Integration.Tests.csproj:25-36` references the AppHost, the gateway, nine
   `Infrastructure` projects and `Shared.Contracts`, and **no** `Api` project. Only `Architecture.Tests` references the `Api`
   projects (`tests/Architecture.Tests/SmartSentinelEye.Architecture.Tests.csproj:31-63`).
2. **Where the test is about the wire shape, the DTO cannot express it, and that was decided explicitly.**
   - spec 264, `plan.md:107`: "`PostAsJsonAsync` with **anonymous objects** so a member can be omitted, never
     `RegisterDeviceRequest`".
   - spec 240, `plan.md:85` and `tasks.md:15-16`: "never `CreateLayoutRequest`. The test must be able to omit `grid`".
   - spec 528, `plan.md:184` builds a contract "from its **wire shape**" and calls that testing "at the join".
3. **The server DTOs are not pure wire records.** ADR-0069 gives request DTOs a custom `Deconstruct` into domain value objects
   (`src/CameraCatalog/Api/Requests/RegisterCameraRequest.cs:16`). So reusing them couples the test project to every context's
   Domain. `EditDraftRequest` exists in two namespaces (LayoutComposition and OverlayDesigner).
4. **For the ~340 ordinary sites, no decision exists.** They are anonymous because the DTOs were out of reach, and copying a
   sibling's body was each PR's smallest change. Two places record that this copying was deliberate scope discipline:
   - spec 240, `plan.md:88-89`: "copy locally, do not refactor the existing suites";
   - `PlantFloor.cs:20-25`: "is worth doing and is not this change".

This is the substance of **Q1**, answered (a) at gate 1: test-local wire records (§9).

## 3. Goal

A test author writes a request body once, in a type the compiler checks, and sets up a common precondition in one line. The
suite sends **the same requests** and checks **the same things** as before, and the spec can show that rather than assert it.

## 4. User stories (test author's point of view)

Priorities follow dependency as well as value:
- US0 is the foundation. Every later slice compares its request log against a base that already records one.
- US1 carries the pin harness that every later slice relies on.
- US2 needs US1's camera body.
- US3 is the fan-out.
- US4 shares no code with US1-US3, but it shares files with the EventIngestion and Automation slices, so it runs last (§8).
- US5 runs right after US1, as a ratchet.

### US0: The suite's requests can be compared across two CI runs (foundation, sequenced first)

"When I refactor a test, I can show that the real stack received the same requests as before, in the same order and from the
same principal: same method, target, path, query, the headers that matter, and body. I read that from two CI runs, not from my
own diff."

**Why first**:
- Q2 was answered "also compare request logs". A comparison needs a base log, so the recorder must be on `develop` before the
  first refactoring slice is cut.
- This is the only slice that edits `Fixtures/FixtureHttpClients.cs`.

**Independent test**:
- Docker-free (`Category=FixtureLogic`): the normaliser's and the recorder's own tests are observed red first, then green.
- On CI, two runs of the same commit compare equal (the control, §5.5), and the full suite is green with the recorder on.
- The existing `Fixtures/FixtureRetryPolicyTests` pass unmodified.

```gherkin
Scenario: a request is recorded as the test sent it (happy path)
  Given a test in the Aspire collection posts a layout to "/layouts?fabId=dresden" as op-multi with If-Match "3"
  When the recorder writes its entry
  Then the entry names the test, the target resource "layout-composition", POST, the path and the query
  And it carries If-Match "3", the principal op-multi and the canonical body
  And no bearer token, password or raw identifier is in the file

Scenario: a reference that changes identity still shows (conflict)
  Given the base run sends POST /layouts, then GET /layouts/<the identifier it was given>
  And the slice run sends the GET for a different identifier
  Then the base entry reads /layouts/<id#1>, the slice entry reads /layouts/<id#2>, and the comparison reports the test as different

Scenario: two runs of the same commit are equal (bad request: a false difference)
  Given the CI run of one commit is re-run
  When the two logs are compared
  Then every test that passed in both runs is identical, or is in the noise register under a named class
  And a difference that no named role explains blocks US0 rather than gaining a mask

Scenario: the recorder does not change what is sent (auth and transport)
  Given a fixture client sends a POST whose body is JsonContent
  When the recorder reads the body
  Then it serialises a copy of the value and never buffers the content
  And framing, headers and the single attempt that FixtureRetryPolicyTests asserts are unchanged
```

### US1: A camera body is typed, and shown unchanged (Priority: P1)

"When I need a camera, I build its body with `new RegisterCameraBodyBuilder()` and override only what my test is about. A
misspelled member does not compile. The JSON that goes out is the JSON that went out before."

**Why P1, and why cameras**:
- `POST /cameras` has one shape (`{name, rtspUrl}`) across 44 bodies in 37 files.
- Its records are the simplest, so this is the smallest slice that can carry the equivalence harness (§5) on its first use.
- Every layout setup needs a camera, so US2 depends on it.
- The slice owns `CameraCatalog/` only, and the `Fixtures/LayoutRequests.cs` body.

**Independent test**:
- Docker-free: the camera pins are green.
- On CI: every test class in `CameraCatalog/` reports `Passed` in the slice's four integration trx shards.
- The test-name inventory and the assertion inventory are identical to the base (§5).
- Compared against the parent commit's run, the request log reports 0 tests as different (§5.5).
- See §7 for the full procedure.

```gherkin
Scenario: a body from the builder sends what the anonymous body sent (happy path)
  Given GetCameraIntegrationTests.cs:122 registers with new { name, rtspUrl = $"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264" }
  When the site builds the same body with the camera body builder, passing the same two expressions
  Then the camera pin is green: the builder's JSON is wire-equivalent (§5.1) to the anonymous original
  And every test in the class reports Passed in the slice's CI trx
  And the file's assertion inventory is byte-identical to the base, or differs only under §5.2's consolidation rule

Scenario: a misspelled member no longer compiles (compile-time drift)
  Given a test author writes rtspUri where the wire member is rtspUrl
  When the test project builds
  Then it fails to compile
  # today `new { rtspUri = … }` compiles, and the server answers 400 for the missing rtspUrl only because the member is required

Scenario: a copy that asserted 201 still asserts 201 (conflict between copies)
  Given 18 private copies assert StatusCode.ShouldBe(Created) and 6 call EnsureSuccessStatusCode()
  When their bodies move to the builder
  Then each site keeps exactly the check it had, and none is loosened or tightened (FR-005)

Scenario: a body that is wrong on purpose is left alone (bad request)
  Given RenameCameraIntegrationTests.cs:262 sends a PATCH carrying both name and rtspUrl and expects 400
  When it is migrated
  Then the builder still produces both members, because the shape is valid and only the rule refuses it, and the test still asserts 400
  And AbsentDeviceIdentifierIsRefusedIntegrationTests.cs is not edited at all (FR-007)

Scenario: an operator in another fab (auth and multi-fab)
  Given a site posts to "/cameras?fabId=dresden" as op-multi, or to "/cameras" with no fabId as a single-fab operator
  When it uses the builder
  Then the path, the query string (including the absence of fabId) and the client's principal are unchanged
  And the body carries no fab
```

### US2: A published layout in one line (Priority: P2)

"When my test needs a published layout (a camera, a one-tile layout, revision 1 published), I call one helper and get its
identifier back. When I need a layout or wall body, I build it."

**Why P2**:
- It is the brief's own example.
- It adds the shared helper and replaces the two `PublishedLayoutAsync` copies in `LayoutComposition/` and
  `CreateAndPublishAsync`. The copies in `Automation/` and `ServiceDefaults/` move in those folders' slices, so no slice edits
  another's folder (§8).
- It types the single-tile shape that is written 28 times.
- It needs US1's camera body.

**Independent test**:
- Layout and wall pins are green.
- Every class in `LayoutComposition/` passes in CI trx.
- The shared helper's request sequence and check inventory equal each copy's (§5.3).

```gherkin
Scenario: a published layout in one line (happy path)
  Given WallEndpointsTests.cs:449 and WallNameCaseInsensitivityIntegrationTests.cs:40 each carry a private PublishedLayoutAsync
  When they call the shared LayoutRequests helper with their own name prefix and fab
  Then it sends the same four requests in the same order: register camera, POST /layouts, GET /layouts/{id}, POST …/revisions/1/publish
  And it performs the same two EnsureSuccessStatusCode() checks, and returns the layout identifier

Scenario: a stale If-Match still earns its 409 (conflict)
  Given WallEndpointsTests.cs:172 reads staleVersion, switches once with it, then switches again with the same version
  When both new { target = "next" } bodies come from the switch body builder
  Then it still sends staleVersion twice, not a version a helper re-read, and still asserts 409 WALL_STALE

Scenario: a body built without a grid is left alone (bad request)
  Given AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs omits grid, or sends grid = null, on purpose (spec 240)
  Then that file is not edited

Scenario: a layout in dresden (auth and multi-fab)
  Given the helper is asked for fab "dresden"
  Then the camera is registered by op-multi with ?fabId=dresden, and the layout is posted with ?fabId=dresden, as the copies did
  And for "munich" no fabId is sent, as the copies did
```

### US3: Every other context's bodies are typed (Priority: P3)

"Whatever endpoint I call (overlays, variables, rules, events, webhook integrations, devices, kiosks, streams), its body is
typed and its common setup is shared."

**Why P3**: it is the bulk: 359 − 27 (`CameraCatalog/`) − 60 (`LayoutComposition/`) = 272 bodies in the other ten folders. It is mechanical once US1 has established the harness, and it fans out
by test folder (§8).

**Independent test**: per folder slice, the same evidence as US1, scoped to that folder.

```gherkin
Scenario: an idempotent replay still replays (happy path, ADR-0142)
  Given Identity/IdempotentRegistrationIntegrationTests.cs:37 registers a device twice under one key
  When both bodies come from the device body builder with the same inputs
  Then the second answer replays the original credentials, as before

Scenario: a key reused with a different body is still refused (conflict)
  Given ServiceDefaults/IdempotencyKeyReuseAcrossContextsIntegrationTests.cs:28 sends one key with two rule bodies that differ only in name
  When both come from the rule body builder
  Then they differ in exactly that member, the pins hold for both, and the test still asserts 422 IDEMPOTENCY_KEY_REUSED

Scenario: decimal scale is part of the fingerprint (bad request: a false mismatch)
  Given an overlay element sends normalizedX = 0.5m
  When it comes from the builder
  Then it still serialises as 0.5, not 0.50 (IdempotencyFingerprint.cs:28-32), and a pin fails if it does not

Scenario: a caller who does not hold the named fab (auth)
  Given Automation/RuleFabResolutionIntegrationTests.cs:63 posts a rule to "/rules?fabId=munich" as the dresden-only operator
  When RuleBody (:158) becomes a builder call
  Then the client, its token and the query string are unchanged, and the test still asserts 403
```

### US4: An MQTT event payload is built once (Priority: P4)

"When I publish a plant event over the broker, I build its payload with one helper next to `PlantFloor.Payload`, instead of
serialising `{eventId, kind, occurredAt, payload}` by hand."

**Why P4**: it is a different transport, independent of US1-US3, and small (12 copies). `PlantFloor.cs:20-25` asked for it.
- Byte-level care matters here: `InferencePayloadRoundTripIntegrationTests.cs:258` depends on bytes going on the wire unaltered.
- So the pins compare **exact strings**, not the canonical form.
- The request log does not see MQTT (§5.5), so the pins are the only proof for this story.
- 11 of the copies sit in `EventIngestion/` and 1 in `Automation/FirstEventSplitTests.cs:123`. Running US4 beside those
  folders' slices would put two slices in one file, so US4 runs last (§8).
- 2 copies stay raw. `EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs:196` omits `payload` on purpose, and its
  file is held whole, like the other files about a missing member (§6.1, [J4]). So US4 migrates 10.

```gherkin
Scenario: a hand-serialised payload is replaced by the shared one (happy path)
  Given OutageRecoveryIntegrationTests.cs:251 serialises { eventId, kind, occurredAt, payload = new { note } }
  When it uses the shared payload builder with the same values
  Then the serialised string is identical, member order included
```

### US5: The end state cannot erode (Priority: P5, sequenced right after US1)

Q3 was answered yes. "When I add a request body as an anonymous object or a hand-written JSON string, the build fails and tells
me which file and count are over."

**Why right after US1, and not last [J7]**:
- A red story has to be observed red. A guard added after the last site moved would arrive green.
- The migration spans 12 slices, and other features keep adding tests meanwhile. `PlantFloor.cs:20-25` recorded five copies,
  and there are now twelve. A guard that arrives last lets the count grow for the whole run.

**Shape**:
- **A hand-written text scanner** in `tests/Architecture.Tests`, following `HandlerDeconstructionScanner` and
  `RepositorySource`, with sample-source tests for its own counterfactuals. No Roslyn package: Architecture.Tests references
  none, and FR-010 adds none.
- **What it counts**, per file under `tests/Integration.Tests` except `Builders/`: anonymous object creations (`new` followed by
  `{`, across a line break too), and `StringContent` bodies with `application/json`. The only anonymous objects in `Builders/`
  are the pins' row A, which FR-003 governs.
- **A ratchet with exact counts.** The allow-list holds the count each file may contain. A count above it fails. A count below
  it also fails, and asks for the allow-list to be lowered, so the list never goes stale.
- **One allow-list file per test folder**, so each folder slice edits only its own (ADR-0109, §8).
- **Raising an entry before and after migration.**
  - Until a context's builders exist, a feature that adds a body there raises its file's entry, and the raise shows in the diff.
  - Once a folder's slice has merged, its allow-list is final. A raise after that is a review finding: the guard cannot tell a
    justified raise from an unjustified one.
- **The end state**: the only non-zero entries are the raw set (§6.1), the third-party bodies (F4) and the non-request uses
  (§2.1).

**Independent test**:
- **Red**: the scanner's sample-source tests are run against an empty scanner and fail, and the failure is quoted. Examples:
  "an anonymous body passed to `PostAsJsonAsync` is reported", "a body whose brace opens on the next line is reported", "a count
  below the allow-list is reported".
- **Green**: the scanner is written, and the real-tree test passes with every allow-list at the counts of US5's base.

```gherkin
Scenario: a new anonymous body is refused (happy path for the guard)
  Given CameraCatalog/ is migrated and its allow-list says GetCameraIntegrationTests.cs holds 0
  When a test author adds new { name, rtspUrl } to that file
  Then Architecture.Tests fails, naming the file and the count 1 against 0

Scenario: a migrated folder that forgets to lower its allow-list (conflict)
  Given a folder slice moves 6 bodies out of a file whose allow-list says 6
  When Architecture.Tests runs
  Then it fails, naming the file and asking for 0

Scenario: a body that is wrong on purpose stays allowed (bad request)
  Given AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs holds its anonymous bodies on purpose (spec 240)
  Then its allow-list entry keeps their count for the life of the feature
```

## 5. Proving "behaviour-preserving": the evidence, not the assertion

The tests are what changes, so "the covering tests pass unmodified" (constitution §Testing) cannot apply literally. ADR-0162 §6
meets the same problem for e2e. The obligation is stated as five claims, each with its evidence.
- §5.1-5.4 need no Docker, or read CI artifacts that already exist.
- §5.5 is the stack-level proof the human asked for at gate 1 (Q2).
- **The pins prove literal values; the log proves structure.** §5.5 explains why neither replaces the other.

### 5.1 The requests carry the same bodies: wire-equivalence pins

**Mechanism.**
- **One pin per (endpoint, shape) pair: at most 61, fewer once the raw set (FR-007) is excluded.** A pin is a Docker-free
  unit test in Integration.Tests. It has **two rows against one expected JSON value**:
  - **Row A, the original.** The anonymous object, copied **verbatim** from a cited `file:line` on the base commit, with its
    inputs fixed.
    - It is serialised with `JsonSerializerOptions.Web`, which is what `PostAsJsonAsync` and `JsonContent.Create` use when
      given no options.
    - It is committed and observed **green before any builder exists**. That commit is the characterisation.
  - **Row B, the replacement.** The builder, called with the same fixed inputs. It is added with the builder. Row A stays
    **unmodified**.
- **Wire-equivalent** means equal after a canonical form that applies **only** these normalisations. Each one follows from how
  the server binds:
  - **N1, member order**, outside `JsonElement`-typed members.
    - System.Text.Json binds by name.
    - The fingerprint re-serialises the *bound* DTO in declaration order (`IdempotencyFingerprint.cs:16-22`).
    - Order **inside** a `JsonElement` member (`payload` of manual and webhook events) is kept, because it is re-serialised
      verbatim (`:26-28`).
  - **N2, string escaping and Content-Type charset.** Strings compare by decoded value, so an ampersand that System.Text.Json
    writes as a `\u`-escape equals a literal one.
    - This applies when a hand-written `StringContent(..., "application/json")` moves to `JsonContent`: the header becomes
      `application/json; charset=utf-8`, and framing moves from `Content-Length` to chunked.
    - ASP.NET reads a JSON body as UTF-8 either way.
    - The suite already mixes both forms today.
  - **N3, absent ≡ `null`, for an enumerated list of members only.** A member qualifies when it binds to a **nullable
    positional parameter with no default**, so it binds identically either way and fingerprints identically. The plan lists
    them with `file:line`. Examples:
    - `DefineVariableRequest.InitialValue`, `TruthyLabel`, `FalsyLabel`;
    - `SwitchWallSceneRequest.Layout`;
    - `ElementRequest.Text`, `FontSizePx`;
    - `TileRequest.OverlayIdentifier`;
    - the seven optional `CreateRuleRequest` members.

    **Explicitly not** for:
    - `PatchCameraRequest`: its `init` defaults are `string.Empty`, so absent and `null` bind differently;
    - `TileRequest.RowSpan` and `ColSpan`: they default to 1;
    - any `JsonElement`: absent is `Undefined` and `null` is `Null`, and `MissingPayloadIs*` depends on the difference;
    - any `required` member.
- **Numbers compare by token text**: `0.5` ≠ `0.50` and `48` ≠ `48.0`, because the fingerprint keeps a decimal's scale
  (`:28-32`). Arrays compare in order.
- **Every site's inputs reach the builder unchanged.** The expression a site assigned to `name = <expr>` is the expression it
  passes to `.WithName(<expr>)`, textually, so the diff shows the mapping.
  - Run-unique values keep their generating expression per site, prefix and length included. Examples:
    `$"Cam-{Guid.NewGuid():N}"[..12]`, `Random.Shared.Next(2, 250)` (`LayoutRequests.cs:50-51`), and `"W296-"` versus `"W-"`.
  - Builder defaults equal the most common literal of the sites they replace, so a site that overrode nothing stays
    identical.

**The pins remain the primary proof for each shape** (Q2). They compare literal values exactly and need no stack. What they
cannot see is the stack itself: a request that a refactor added, dropped, reordered or redirected, a header that moved, or a
principal that changed. §5.5 covers that.

### 5.2 The tests check the same things: assertion inventory

Specs 137 and 227 used this, and it is reused unchanged: `specs/227-one-copy-of-the-failure-diagnosis/assertions.sh`.
- Every statement containing `.Should`, whitespace-collapsed, per migrated file, hashed. It is **byte-identical** before and
  after, with one exception decided at the Phase 3 gate, the **consolidation rule**: a file in which a private copy is replaced
  by a call to a shared helper may differ only by removals, every removed line must appear in that copy's §5.3 check
  inventory, and the helper's file gains exactly that inventory, once.
- **The inline-body rule, decided by the owner on 2026-12-20.** It was first a two-line exception in S1, and it became general
  in S3:
  - It covers a statement whose checked request carries its own body inline. An example is
    `(await SendCorrectionAsync(…, new { name = renamed }, …)).StatusCode.ShouldBe(…)`.
  - That statement's inventory line may differ only in that body argument, where the argument becomes a builder call with the
    same input expressions, in the same order. Nothing else in the statement changes.
  - Every slice that uses the rule quotes each such line before and after in its PR. It covers no other kind of statement
    change.
- The plan extends the extractor to `EnsureSuccessStatusCode()` and `Assert.` statements, and states the extension, because a
  setup check is an assertion too (§2.3).
- **No normalisation is allowed** (spec 227 plan, line 182). A changed hash **blocks** the slice; the engineer does not
  adjust anything to restore it (ADR-0144).

### 5.3 A consolidated helper does exactly what each copy did

The only place assertions legitimately move is a copy that becomes a call to a shared helper. For each consolidated family, the
plan records, per copy and for the shared helper, two inventories:
1. **the request sequence**: method, path template, query string, headers (`Idempotency-Key`, `If-Match`,
   `If-None-Match`) and principal;
2. **the check inventory**: every `Should*`, `EnsureSuccessStatusCode()` and `throw`.

A copy is replaced **only if both inventories are equal to the helper's**. Otherwise the shared code stops at the body, or
returns the `HttpResponseMessage`, and the call site keeps its own check line. That is the camera case (§2.3). Each extracted
helper gets **one deliberate break**, as ADR-0162 §6 does:
- its check is altered once;
- a consuming test is observed red on it;
- the change is reverted.

### 5.4 The same tests ran and passed

- **The test-name inventory is identical before and after.** `dotnet test … --list-tests` does not need Docker
  (`.github/workflows/ci.yml:603-606` uses it). Nothing is renamed, deleted or added, except new pins.
- **Every test in every migrated class reports `Passed`** in the slice's four `integration-test-results-<n>-of-4` trx artifacts
  (`ci.yml:462-496`). The base run's trx is cited for the same classes. Phase 1 read no CI artifacts. The plan names the
  base run.
- **CI cannot vouch for tests it never runs.** The integration shards exclude `Measurement`, `Disruptive` and `Maintenance`
  (`ci.yml:457`).
  - 20 files hold tests that carry one of those categories.
  - Up to 15 of our own-service bodies, in 8 of those files, may sit in such tests. Examples: the `DefineVariableAsync` copies
    in `Automation/AcceptToDecideLatencyTests.cs`, `FirstEventSplitTests.cs` and `FirstPublishPerTypeTests.cs`, and the
    `RegisterAsync` copy in `StreamDistribution/StreamHealthTransitionTests.cs`.
  - For those tests the only evidence is the pins and the assertion inventory, unless a slice runs them on a machine with Docker.
  - The plan lists them per test. Each slice's PR names the ones it touched.

**Assertion strength is preserved by construction:**
- no assertion statement may change (§5.2);
- a consolidated copy keeps an identical check inventory (§5.3);
- no test may disappear (§5.4).

A stronger assertion is also a behaviour change, and is out of scope like a weaker one.

### 5.5 The stack received the same requests: request-log comparison (Q2)

Decided at gate 1: every slice of US1-US4 also carries stack-level evidence. US0 builds it.

**What is recorded.** `FixtureHttpClients.Configure` adds a `DelegatingHandler` **outermost**, ahead of the resilience handler.
It therefore records each request the test made once, not once per retry attempt. It writes one JSON line per request with:
- **the test**: the test method's full name and its invocation number, which keeps theory rows apart [ASSUMPTION A5];
- **the sequence number** within the test;
- **the target**: the Aspire resource name, resolved from the request's authority. Never the port, which changes every run;
- **the method, the path and the query string** in the order sent, with roles applied (below);
- **every request header** except a closed list of transport headers: `Host`, `Content-Length`, `Transfer-Encoding`,
  `traceparent`, `tracestate`, `baggage`, `User-Agent` and `Accept-Encoding`.
  - Headers are allowed by default, so a header a refactor adds still shows.
  - Today the tests set `Authorization`, `If-Match`, `If-None-Match`, `Idempotency-Key`, `Sec-Fetch-Dest`, `Origin`, `X-Fab`,
    `Cache-Control` and the CORS preflight headers.
- **`Content-Type`** as its media type, without parameters (N2);
- **the body**, parsed and written again with roles applied: members in the order sent, numbers as sent, strings decoded. A
  body that is not JSON is recorded as its type and length.

Requests made outside any test, such as the fixture's start-up and background loops, are counted but not compared.

**How run-random values are normalised: by role, at write time, numbered in order of first appearance within the test** [J8].
- No raw value of these roles is ever written, so no token or secret reaches the artifact.
- No blanket mask exists that could hide a real change, because each role keeps the **structure**. A value seen twice keeps
  its number, so a reference that changes identity shows up as a different number.

| Role | Recognised as | Written as | Measured source |
|---|---|---|---|
| R1 identifier | a Guid in D or N format, anywhere | `<id#n>`; `Guid.Empty` stays verbatim | 342 `CreateVersion7()` and 183 `NewGuid()` calls; server-assigned identifiers |
| R2 sliced identifier | a run of 8 or more hex digits inside a string | the text around it kept; the run as `<hex{length}#n>` | 35 slices of `CreateVersion7():N`, and the `NewGuid():N` slices such as `$"Cam-{Guid.NewGuid():N}"[..12]` |
| R3 instant | an ISO-8601 date-time, in a body or in a decoded query value | `<instant#n>`, one numbering for both | 301 `UtcNow` uses in 85 files |
| R4 principal | `Authorization: Bearer` carrying a JWT | `jwt:<preferred_username or azp>`, read from the payload without validation; R1 and R2 then apply to a generated client name | every authenticated client |
| R5 secret | a bearer that is not a JWT; a JWT inside a body; Basic credentials; a string under a member or query parameter named `password`, `secret`, `clientSecret`, `client_secret`, or `token` when it is not a JWT | `<secret#n>`; `<jwt:principal#n>`; `basic:<user>` | webhook bearer tokens; WHEP tokens in `/streams/authorize` bodies |
| R6 idempotency key | the `Idempotency-Key` header | `<key#n>` | 21 header sets in 16 files |
| R7 random octet | the last octet of `rtsp://10.0.5.<n>/h264` | `rtsp://10.0.5.<octet#n>/h264` | `Random.Shared.Next(2, 250)` at 14 sites, the suite's only use of `Random` |
| R8 paging cursor | the decoded value of a `cursor` query parameter | `cursor=<cursor#n>` | server-issued paging cursors, which encode an instant; found by the first same-commit control (runs 50501446097 and 50503739916) |

Some values are kept verbatim, because they are deterministic within a test and the edge cases depend on them:
- `If-Match` and `If-None-Match` versions;
- revision numbers in paths;
- `fabId` values;
- literal names and kinds.

**What the log does not prove: the literal value of a run-random role.**
- A fixed Guid literal and a generated one are both written `<id#n>`.
- `rtsp://10.0.5.12/h264`, a literal at 4 sites, is written `<octet#n>` like a random one.
- So a literal changed inside a role is invisible to the log. The pins compare literals exactly (§5.1), and FR-003's textual
  rule keeps each site's expression. That division of labour is why both proofs exist.

**The control: two runs of the same commit.** US0's own head runs twice in CI, and the two logs are compared. US0 is not done
until every difference is explained by a **named** class:
- **A run-random difference** gets a named role, with its pattern and measured source, added to the table above.
- **Order or count noise** goes into a committed **noise register**, per test, with its class:
  - *Poll count*: repeated identical entries, which the comparison collapses to one, renumbering the roles of what remains by
    first appearance. Consecutive identical `GET` and `HEAD` requests collapse in every test; a repeated write keeps its count
    unless the register names the test. Polling is common: `Task.Delay` appears
    in 86 files, alongside helpers such as `WaitForAsync` and `PollUntilSuccessAsync`.
  - *Order*: concurrent requests whose order varies. These are compared as a multiset, with the numbers stripped from roles.
  - *Name suffix*: a name ending in a hex suffix of 4-7 digits, generated per run. The suffix is compared as a value
    numbered by first appearance, ignoring case; the rest of the string compares exactly.
  - *If-Match value*: a test whose version read races, so the `If-Match` it sends varies. Its `If-Match` values are ignored.
  - An entry may name a list of classes, applied together in the order name-suffix, timestamp-name, if-match-value,
    poll-count, order. Each entry carries the ids of the two same-commit runs that showed it.
    `Task.WhenAll` appears in 17 files.
  - *Timestamp-only names*: 5 of the 35 sliced `CreateVersion7()` names keep 12 or fewer hex digits, which is only the
    millisecond timestamp. For example, `EventIngestion/IngestBackpressureIntegrationTests.cs:38` keeps 8. Whether two such
    names are equal depends on timing, so their numbering can differ between runs.
- **No rule may be added because base and slice differ.** A new role or register entry needs a same-commit control that shows
  the variation. Otherwise a slice could mask exactly the change it is meant to show.

**Where the log goes.**
- The recorder writes only when an environment variable names a file. Local runs and the Docker-free step write nothing.
- The integration-shards job sets that variable to `tests/Integration.Tests/TestResults/request-log/shard-<n>.jsonl`, beside
  the trx, and adds the path to the existing `integration-test-results-<n>-of-4` upload (`ci.yml:462-496`).
  - That is two lines of `ci.yml`, owned by US0.
  - The `--filter` lines that `IntegrationTestSelectionTests` parses are not touched.
- A test's lines are held in memory and appended when the test ends, after its last request and outside every measured
  window, so no file I/O sits on a request's path. A run that hangs loses only the hung test's lines, and such a run is red
  anyway.

**How two logs are compared.**
- A committed comparison program reads both runs' logs. It also reads the same N1-N3 allow-list file the pins read, so the two
  proofs cannot disagree about what is allowed.
- It is a Node script, `scripts/request-log-compare.mjs`, with a `node --test` guard. The plan chose it over the .NET 10
  file-based program this spec first proposed [J9].
- For each test that passed in both runs (according to the trx), it reports one of four outcomes:
  1. **identical**, after collapsing consecutive identical `GET` and `HEAD` requests (a repeated write keeps its count);
  2. **allowed**: differences of class N1-N3 only, each listed;
  3. **register**: a difference of the class the noise register names for that test;
  4. **different**: anything else. This blocks the slice, and the engineer does not adjust a rule to clear it.
- A test in the slice's trx only, and passed there, is **new**: listed by name, and it does not block (FR-006 allows new
  tests).
- A test in the base's trx only is **different**: it was removed or renamed in the slice.
- A test that passed in both runs but has no log line in either is **unlogged**: listed by name, and it does not block.
- A test with entries in one log only is **different**.
- A test that did not pass in both runs is re-run, not compared.
- **A slice cannot clear itself.** A slice that changes the recorder, the noise register or the comparison program is refused
  before anything is compared (exit 1). Those changes land in their own PR (ADR-0195 §7).

**When it runs.** The slice's log exists only once its PR's CI run has finished. So the comparison runs when that run is green,
as part of the merge decision (FR-014), and the lane runs it (§0). Its summary is posted to the PR: the count per outcome, and
every test that is not identical.

**Which runs it compares, and what that costs.**
- **The base** is the CI run of `develop`'s tip, which the slice is rebased onto: the merge base of the slice head and
  `develop`, called the slice's **parent** throughout this spec. It is not the head's first parent, because a slice has
  several commits. A push to `develop` always runs the full suite
  (`scripts/classify-ci-diff.sh:37-39`), so that run normally exists. **The other run** is the slice's own PR run.
- **Two CI runs per slice, and usually both happen anyway.** Extra runs are needed when:
  - the base run was cancelled by a later push (`ci.yml:21-23`, `cancel-in-progress`), or its artifact expired
    (`retention-days: 14`, `ci.yml:496`). The slice then re-runs the base with `workflow_dispatch` on a branch at that commit;
  - a rebase moves the parent. CLAUDE.md requires rebasing every parked branch after every merge, and each rebase restarts the
    comparison against the new parent's run;
  - a test flaked in either run. It is re-run before it is compared;
  - for US0 alone, the control needs one more run.
- **The comparison covers every test, not only the slice's folder.** A shared helper change reaches far beyond its own folder.
  US2's change to `LayoutRequests`, for example, reaches the 22 files that call `RegisterCameraAsync`, and a whole-suite
  comparison sees all of them.

**What the recorder cannot reach, stated as residuals.** It sees only clients built through the fixture's
`IHttpClientFactory` (`AspireFixture.cs:356`).

| Not recorded | Where | Own-service bodies it carries |
|---|---|---|
| Keycloak clients | `CreateKeycloakClient` (`AspireFixture.Auth.cs:54-62`), 68 calls; the admin client in `Identity/KioskInheritedPrivilegeIntegrationTests.cs:267` | none (third party, F4) |
| `StreamDistributionThrottleProbe` | `AspireFixture.cs:537-546`, used in 3 files | yes: `StreamDistribution/WhepAuthorizeRateLimitTests.cs:660` and `:669`, sent at `:681` |
| The gateway rate-limit client | `ApiGateway/GatewayRateLimitIntegrationTests.cs:146` (`new HttpClient`) | none |
| In-process hosts | `ApiGateway/GatewayTestHost.cs:34`, `LayoutComposition/LayoutHubCorsTests.cs:212`, `ApiGateway/GatewaySecurityHeadersProxyTests.cs` | none |
| RabbitMQ management | `AuditObservability/AuditQueueProbe.cs:53`, `Automation/FirstPublishPerTypeTests.cs:135` | none (third party) |
| SignalR hub connections | 11 files | none |
| MQTT publishes | US4's 12 copies | not HTTP; US4's pins compare exact strings |
| Tests CI does not run | §5.4: 20 files | up to 15 |

The throttle probe stays outside on purpose: its tests measure its isolation from the shared pipeline. Its bodies are covered
by the pins only.

## 6. Edge cases

### 6.1 Bodies that are wrong on purpose stay raw (the raw set)

Whole files whose subject is the body's shape are **not edited**:
- `LayoutComposition/AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs` (spec 240): 8 anonymous bodies, including the
  explicit `grid = (object?)null` at `:59`.
- `Identity/AbsentDeviceIdentifierIsRefusedIntegrationTests.cs` (spec 264): 3 anonymous bodies and 2 hand-written strings.
- `EventIngestion/MissingPayloadIsRefusedIntegrationTests.cs` (spec 173): 3 bodies, of which the setup body at `:86` is held
  with its file.

Two single sites are held as well:
- `OverlayDesigner/OverlayGeometryValidationIntegrationTests.cs:170` (`{name}` with no `elements`).
- `EventIngestion/AnonymousIngestIsRefusedTests.cs:55` (the unknown `source`, F1).

That is **16 anonymous bodies and 2 strings**. One MQTT file is held whole as well:
`EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs`, whose payload at `:196` omits `payload` on purpose. Its 2
payloads are not HTTP bodies and are not in the 16 (US4).
- `Fixtures/FixtureRetryPolicyTests.cs:54-91` sends `"{}"` to a fake handler, not to the stack. It is out of scope.
- Bodies whose **values** are invalid but whose **shape** is valid are migrated. Examples: an overflowing grid, an
  out-of-range geometry, a blank name. Builders therefore validate, clamp, round and normalise **nothing** (FR-002).

### 6.2 Idempotency (ADR-0142, spec 302)

16 files send `Idempotency-Key`. 6 assert `IDEMPOTENCY_KEY_REUSED`.
- The key, its header, and *which* member differs between two bodies under one key are all preserved.
- Decimal scale and `JsonElement` member order are fingerprint-relevant (`IdempotencyFingerprint.cs:24-33`). The pins
  compare them strictly (N1, numbers).
- The fab binding (query `fabId`) is a URL concern and is covered by FR-004.

### 6.3 `If-Match` concurrency (ADR-0113)

49 files send `If-Match`.
- The version-reading helpers "can never provoke a 409" (`LayoutRequests.cs:11-15`, `VariableRequests.cs:11-15`). So a site
  that sends a version of its own is never moved onto one.
- A site that reads the version at a chosen moment keeps reading it there. Examples: `readAt` and `bothRead` passed to
  `OverlayRequests.Conditional` and `VariableRequests.Conditional`.
- A `428` test, which sends no `If-Match` at all, keeps sending none.

### 6.4 Multi-fab

72 files carry `?fabId=`.
- **Presence and absence of `fabId` are both behaviour.** Absence exercises fab resolution from a single-fab principal.
  So the query string is preserved per request, and no helper adds a default `fabId`.
- `LayoutRequests.RegisterCameraAsync` switches principal for any fab other than munich (`:41-44`), and keeps doing so.
- The only body that carries a fab is the webhook rotation `{fabId}`, which is migrated like any other member.

### 6.5 Measured windows

14 files time a window and also send bodies. Examples:
- `SystemVariables/NFR_VariableResolutionLatencyTests.cs`;
- `StreamDistribution/WhepHandshakeLatencyTests.cs`;
- `CameraCatalog/CommandLatencyTests.cs`;
- `OverlayDesigner/OverlayPushIntegrationTests.cs`.

`OverlayRequests.cs:12-15` already warns against its version read "inside a measured window". No request and no serialisation
moves across a stopwatch boundary (FR-004). A builder's `Build()` runs where the anonymous object was constructed.

### 6.6 Other

- **PATCH absence is semantic.** `PatchCameraRequest` treats an absent member as "unchanged". Its body type omits unset
  members (N3 does not apply).
- **Retries are untouched.** No builder touches a client. The fixture's no-retry-for-POST policy stays as it is
  (`FixtureHttpClients.cs:24-28`).
- **Third-party wire shapes stay as they are.** The 24 Keycloak-admin and MediaMTX bodies are not our contract. `RealmProbe`
  already owns the Keycloak ones.
- **The CI shard filters** list test **classes** (`ci-shards/README.md`). Helper and builder files are not classes under test
  and need no entry. New pin classes do (§8).
- **The recorder's own edge cases** are in §5.5 and FR-013:
  - retries: it sits outermost;
  - polling: consecutive identical `GET` and `HEAD` requests collapse, and the noise register's *poll-count* class covers
    the rest;
  - concurrency: the noise register;
  - theory rows: the invocation number;
  - requests outside any test: counted, not compared;
  - flaked tests: re-run, not compared.

## 7. Independent end-to-end test procedure (per slice; US1 shown)

1. **Before, on the base commit**:
   - capture the assertion inventory of every file the slice will touch (§5.2);
   - capture `dotnet test tests/Integration.Tests --list-tests` (no Docker);
   - identify the parent commit's CI run, and confirm that its four trx and four request logs exist (§5.5).
2. **Characterisation commit**: add the camera pins with row A only, and run them with
   `dotnet test tests/Integration.Tests --filter "Category=FixtureLogic&FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders."`.
   They are green, and the output is quoted in the PR.
3. **Builder commit**: add row B. The pins are green, and row A's lines are unmodified (`git diff` shows additions only).
4. **Counterfactuals**, each observed and reverted:
   - **M1**: rename a body record member. The build fails at every site.
   - **M2**: change the builder's default `rtspUrl`. The pin goes red.
   - **M3**: drop a member. Red.
   - **M4**, in the first slice whose bodies carry a decimal (OverlayDesigner): write `0.50m` for `0.5m` in the builder. Red.
   - **M5**: send `null` for an absent `PatchCamera` member. Red.
5. **Migration commits**: re-extract the assertion inventory (identical) and the test list (identical).
6. **CI**: every class in `CameraCatalog/` reports `Passed` in the four trx of the slice head.
7. **Request log**, once the PR's run is green:
   - download both runs' `integration-test-results-<n>-of-4` artifacts (`gh run download`);
   - run the comparison program;
   - it reports **0** tests as different, and its summary is posted to the PR before the merge (FR-014).
8. **Re-count**: the syntax walk finds **0** anonymous camera bodies and **0** hand-written camera strings in `CameraCatalog/`.
   US5's allow-list for `CameraCatalog/` says the same.

## 8. ADR-0109: keeping slices disjoint

**Contention files** in this work:
- `tests/Integration.Tests/Fixtures/*`: the fixture, `FixtureHttpClients.cs` and the four `*Requests` helpers, used by every
  folder;
- `tests/Integration.Tests/ci-shards/shard-*.filter`: any new test class;
- `.github/workflows/ci.yml`: US0's two lines only;
- US5's allow-list. It is split into one file per test folder, so it is **not** a contention file.

The test project file is not a contention file: Q1 = (a) adds no project reference.

**Rules:**
0. **US0 runs first and alone.** It owns:
   - `Fixtures/FixtureHttpClients.cs`;
   - the recorder and its normaliser, as new files under `Fixtures/`;
   - the assembly-level test-scope attribute;
   - the noise register;
   - the two `ci.yml` lines;
   - the comparison program under `scripts/`.

   No other slice edits these. A slice that meets a run-random value with no role is blocked by its comparison (§0). The role
   is then added on its own, in the supervised lane, with same-commit evidence (§5.5). It never lands in the PR it would clear.
1. **US1's first slice is the foundation of the pins and runs alone, after US0.** It creates:
   - `tests/Integration.Tests/Builders/` (ADR-0054's location);
   - the canonical comparer and the pin base;
   - **one** shard clause, `FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders.`, added once to one shard file.
     Every later pin class lands in that namespace without touching a filter again **[J5]**.
2. **After it, a slice owns:**
   - new files under `Builders/<Context>/` for the contexts whose bodies it introduces;
   - `tests/Integration.Tests/<Folder>/**` for the one test folder it migrates;
   - that folder's US5 allow-list file, which it lowers in the same PR.

   US5 creates every allow-list file, at its base counts.

   Builders are new files, so two parallel slices never edit the same builder.
3. **Each `Fixtures/*Requests.cs` file has one owning slice per batch**:
   - `LayoutRequests.cs`: US1, then US2, serially;
   - `OverlayRequests.cs`: the OverlayDesigner slice;
   - `VariableRequests.cs`: the SystemVariables slice;
   - `RuleRequests.cs` builds no body and is not touched;
   - `PlantFloor.cs`: US4.

   The `Fixtures/` allow-list file follows the same ownership. That is why US4 and the sweep do not run side by side.
4. **A folder slice may start once the builders for every context it posts to are merged.** Measured folder × context matrix
   (anonymous bodies):

| Folder | Bodies | Files | Cam | Lay | Ovl | Var | Aut | Evt | Idn | Str |
|---|---|---|---|---|---|---|---|---|---|---|
| `OverlayDesigner/` | 64 | 10 | | 4 | 60 | | | | | |
| `LayoutComposition/` | 60 | 15 | 1 | 57 | 1 | | | | 1 | |
| `EventIngestion/` | 54 | 26 | | | | | | 53 | 1 | |
| `Identity/` | 44 | 21 | | | 1 | | 1 | 5 | 35 | 2 |
| `Automation/` | 36 | 9 | | 5 | | 5 | 15 | 10 | 1 | |
| `StreamDistribution/` | 29 | 14 | 13 | | | | | | | 16 |
| `CameraCatalog/` | 27 (+7 strings) | 18 | 27 | | | | | | | |
| `SystemVariables/` | 24 | 11 | | 3 | 1 | 20 | | | | |
| `ServiceDefaults/` | 8 | 2 | 1 | 3 | 2 | 1 | 1 | | | |
| `AuditObservability/` | 6 | 5 | 3 | | | 3 | | | | |
| `Fixtures/` (helpers and test classes) | 6 | 4 | 3 | | 1 | 1 | | 1 | | |
| `ApiGateway/` | 1 | 1 | | | | | | | | 1 |

   Mutual dependencies exist:
   - Identity ↔ EventIngestion: 5 webhook-integration bodies in `Identity/`, and 1 rotation in `EventIngestion/`.
   - Automation depends on four other contexts.

   The plan breaks these by order, or by leaving a site to its folder's later slice. It does not break them by letting one
   slice edit another's folder.

A plausible order, for the plan to confirm. It has **12 slices** in the lane, plus the ADR, which is written at Phase 2 in the
supervised lane (§0):
1. US0, US1, US5 and US2, serially. That is four slices.
2. In parallel `[P]`: OverlayDesigner, StreamDistribution with ApiGateway, and EventIngestion. Three slices.
3. In parallel `[P]`: Identity and SystemVariables. Two slices.
4. Automation. One slice.
5. A sweep of ServiceDefaults, AuditObservability and the `Fixtures/` test classes. One slice.
6. US4, alone and last. Its copies sit in `EventIngestion/` and `Automation/`, and it shares the `Fixtures/` allow-list with the
   sweep. One slice.

The `[P]` batches gain less than they appear to. Each merge moves the parent of every other parked PR, and its request-log
comparison restarts against the new parent's run (§5.5).

## 9. Design constraints (locked)

- **Body types are test-local wire records** (Q1 = (a)). They live under `tests/Integration.Tests/Builders/<Context>/`, one per
  body-bearing endpoint, and their member names are the wire names [J6]. The services' `Api/Requests` DTOs are not referenced,
  and nothing moves into `Shared.Contracts`. The consequences were accepted with the answer:
  - a misspelling on the test side fails to compile;
  - a rename on the server side is still caught only at run time, as today: loudly for a required member, silently for an
    optional one;
  - the suite stays an independent statement of the wire shape, as the TypeScript clients are
    (`apps/shared/src/api/cameras.api.ts:32`).
- **Builders** are hand-written and fluent, with defaults (ADR-0054). They have no underscore fields (CLAUDE.md) and are pure
  (FR-002).
- **Tests** use xUnit 2.9.3 (`Directory.Packages.props:18`), Shouldly and sentence-style names (ADR-0052, ADR-0053).
  Docker-free classes carry `[Trait("Category", "FixtureLogic")]`: `IntegrationTestSelectionTests` requires it, and
  `ci.yml:158-175` selects by it.
- **Serialisation** uses `JsonSerializerOptions.Web`, as `PostAsJsonAsync` and `JsonContent.Create` do [ASSUMPTION A1].
- **The stack** is the real AppHost, through `AspireFixture` (ADR-0103). No Testcontainers.
- **No new package**, Roslyn included (FR-010). The guard is a text scanner (US5), and the comparison program needs no package
  (§5.5).

## 10. Requirements

- **FR-001**: Each of the 24 body-bearing endpoints of our services gets **one body type and one hand-written fluent builder**
  with defaults (ADR-0054), under `tests/Integration.Tests/Builders/<Context>/`. The body type is a test-local wire record
  whose member names are the wire names (§9).
- **FR-002**: A builder is pure.
  - It does no I/O, reads no clock, and holds no client, token or fab.
  - It performs no validation, clamping, rounding or normalisation, so the raw-set boundary is shape only.
  - It generates no random value unless every site it replaces generated one, and then with the same expression.
- **FR-003**: Every migrated body is **wire-equivalent** (§5.1) to the one it replaces. One pin per (endpoint, shape) pair
  proves it. Row A is committed and observed green before row B exists, and stays unmodified.
- **FR-004**: Per test, the **request sequence is unchanged**. That covers:
  - method, path, query string (presence and absence of `fabId` included), headers (`Idempotency-Key`, `If-Match`,
    `If-None-Match`) and principal;
  - no request added, removed or reordered;
  - no version read added where a test sent its own version;
  - no work moved into or out of a measured window.

  The request-log comparison (§5.5) observes this on the stack, where the recorder can reach.
- **FR-005**: Assertions are unchanged.
  - The assertion inventory of every migrated file is byte-identical, or differs only under the consolidation rule (§5.2).
  - A helper copy is replaced by a shared helper only when its request sequence and check inventory equal the helper's
    (§5.3). Otherwise the site keeps its own check.
  - No check is loosened or tightened.
- **FR-006**: The discovered test list is identical, apart from the new pins and US0's and US5's own tests. No test class is
  renamed, because shard filters key on class names. No test is deleted or skipped, and no existing test gains a trait.
- **FR-007**: The raw set (§6.1: 16 anonymous bodies and 2 strings, plus the held MQTT file) is not edited by any slice.
- **FR-008**: A shared setup helper is added only for a multi-step setup that has **a second caller in a different file**, as
  the ADR (§0) will decide.
  - Helpers **extend** the existing `Fixtures/*Requests` classes rather than replace them.
  - Existing public signatures and their call sites stay.
  - `LayoutRequests.RegisterCameraAsync` keeps its 53 calls and builds its body through the camera builder **[J2]**.
- **FR-009**: 10 of the 12 hand-serialised MQTT payloads go through one payload builder beside `PlantFloor.Payload`. It
  produces **exactly** the same string, member order included. The other 2 are held raw with their file (US4).
- **FR-010**: Non-goals. Violating any of them blocks the slice:
  - no change under `src/`, `apps/` or `deploy/`, and none to `Directory.Packages.props` or `global.json`;
  - in `.github/`, exactly US0's two lines in the integration-shards job (the log path and its upload), and no `--filter`
    line;
  - no new package (no AutoFixture, Bogus, snapshot library or Roslyn), no Testcontainers, and no new test project;
  - no change to how the fixture boots or to its clients' resilience. US0 adds one handler ahead of the resilience handler,
    and `FixtureRetryPolicyTests` pass unmodified;
  - no fix of any defect found on the way: F1, F2 and F7 are follow-ups.
- **FR-011**: Each slice owns exactly the files §8 assigns it. Two slices touch a shard filter, once each, and both add a
  namespace clause: US0 for its own Docker-free tests, and US1 for `Builders/` (plan, *Shard filters*).
- **FR-012**: The phase-4a evidence is quoted in each PR.
  - Each slice of US1-US4 is **characterisation**. Its PR quotes:
    - the row-A pins passing on the base;
    - the identical assertion inventory and test list;
    - the counterfactuals;
    - the CI trx outcomes for the migrated classes at both ends;
    - the request-log comparison summary, posted before the merge.
  - US0 and US5 are **red**. Their PRs quote their own tests failing first.
- **FR-013**: The request recorder (US0) changes nothing that is sent and nothing that is measured.
  - It never buffers or consumes request content.
    - A `JsonContent` body is recorded by letting the content write a copy of itself, so the log holds the bytes its own
      serialiser options produce.
    - Content that is already buffered is read.
    - Any other content is recorded as its type and length.
  - It sits outermost, so it records the test's requests, not the retry attempts.
  - It does no I/O on a request's path, and writes nothing unless the environment variable names a file.
  - It normalises by role, at write time (§5.5). No raw token, secret, key or identifier reaches the file.
  - A role or noise-register entry is added only with evidence from a same-commit control.
- **FR-014**: A slice of US1-US4 merges only when **both** of these hold:
  - its `verdict` is green;
  - the request-log comparison against its parent's run is clean: no test *different*, and every test compared (§5.5).

  The lane runs the comparison itself once the `verdict` is green (§0, decided 2026-12-19). A comparison that is not clean
  blocks the slice with `agent:blocked` and the comparison's output. It is not retried, and no rule is adjusted to clear it.
  A comparison that could not run, because an input is missing, is completed once and run again (plan, *The merge
  condition*).
- **FR-015**: US5's guard is a text scanner with an exact ratchet per file, and one allow-list file per test folder. Every
  folder slice lowers its own folder's file in the same PR.

## 11. Success criteria

- **SC-001**: Anonymous request bodies to our services outside `Builders/` go from **359 → 16**. All 16 are the raw set, by
  `file:line`. Hand-written JSON strings to our services go from **11 → 2**.
- **SC-002**: Every wire member name of our 24 endpoints is written **once**, in a body type. Elsewhere it appears only in a
  pin's row A or in the raw set. US5 holds this from the slice after US1 onwards.
- **SC-003**: Every duplicated family goes to **0** private copies:
  - 25 camera-registration helpers: bodies always; sends only where the inventories match (§5.3);
  - 4 `PublishedLayoutAsync` and `CreateAndPublishAsync`;
  - 4 one-tile layout bodies;
  - 6 `SampleLabelBody` and 2 near-copies;
  - 3 `CreateWallAsync`, 8 `EnrollKioskAsync`, 10 `RegisterDeviceAsync`;
  - 5 `DefineVariableAsync`, 3 `DefineAsync`, 2 `DefineNumberAsync`;
  - 5 `IngestManualAsync` and 3 manual `Body(kind)`;
  - 10 MQTT payloads; the other 2 are held raw.

  Where a copy's checks differ, its call site keeps them. The per-copy table is in the plan.

  **Except four copies that only CI-excluded tests reach** (gate 2, plan Q3). Each keeps its own send and check and takes a
  builder body: the `DefineVariableAsync` copies in `Automation/AcceptToDecideLatencyTests.cs`, `FirstEventSplitTests.cs` and
  `FirstPublishPerTypeTests.cs`, and the `RegisterAsync` copy in `StreamDistribution/StreamHealthTransitionTests.cs` (plan,
  residual R-9).
- **SC-004**: At most 61 pins, all green. Counterfactuals M1-M5 each turn the build or a pin red.
- **SC-005**: For every slice:
  - the assertion inventory is byte-identical, or differs only under the consolidation rule (§5.2);
  - the test list is identical, plus the new tests;
  - every test in the migrated classes reports `Passed` in the slice head's four trx, as it did in the base run's.
- **SC-006**: `git diff --stat` across all slices touches only:
  - `tests/Integration.Tests/**` and `specs/534-*/**`;
  - US5's scanner, its tests and its allow-list files in `tests/Architecture.Tests/`;
  - US0's two lines in `.github/workflows/ci.yml`, and its comparison program under `scripts/`.

  The ADR lands separately, at Phase 2, in `docs/adr/`. So do ADR-0144's amended-by line and the lane-brief paragraphs in
  `.claude/commands/next-issue.md` and `deliver-board.md` (gate 2, plan Q1).
- **SC-007**: "A published layout" goes from about 20 lines per copy to one call. "A camera body" goes from 4-5 lines to one
  builder expression.
- **SC-008**: For every slice of US1-US4, the comparison against its parent's run reports **0** tests as different, with the
  count per outcome quoted. For US0, two runs of one commit compare with 0 different, and every register entry has a named
  class.
- **SC-009**: At the end, every allow-list entry is **0**, except for files of the raw set, third-party callers and
  non-request uses. US5's sample tests show the scanner red on a planted body.

## 12. Gate 1 decisions (2026-12-19)

The human answered the first draft's four questions. Each answer is applied where it binds:

| # | Question | Answer | Applied in |
|---|---|---|---|
| Q1 | Which type do the builders build? | (a) test-local wire records | §9; FR-001 |
| Q2 | Is the Docker-free evidence enough, or should every slice also carry stack-level evidence? | Also compare request logs | US0; §5.5; FR-013, FR-014; SC-008 |
| Q3 | Should the end state be enforced? | Yes, with a guard | US5; FR-015; SC-009 |
| Q4 | Should the helper rules be recorded as an ADR before the lane starts? | Yes, a short ADR first | §0; written at Phase 2, in the supervised lane |
| Q5 | Who checks the comparison before a slice merges? (asked at the gate-1 review) | The lane, after green; unclean blocks | §0; FR-014; ADR-0195 |

Q2 went against the draft's recommendation. The draft argued two things:
- **A request log is noisy by construction.** §5.5 answers this with role-based normalisation and a same-commit control.
- **It does not reach every client.** That stays true. §5.5 states it as residuals, rather than letting the log be read as
  covering more than it does.

## 13. Out of scope (recorded, not absorbed)

| # | Item | Why not here | Follow-up |
|---|---|---|---|
| F1 | `AnonymousIngestIsRefusedTests.cs:55` sends `source`, which the DTO never had | Removing it changes the bytes sent, so it is a behaviour change | Its own small issue after this feature |
| F2 | CLAUDE.md:282 says `Shared.Contracts` holds HTTP DTOs | Documentation drift, and not a test change | Doc issue |
| F3 | Typing `LayoutRequests.PatchAsync`/`OverlayRequests.PatchAsync`'s `object body` parameter | Changes 16 call sites' signatures for no wire difference | After US3, if wanted |
| F4 | Keycloak-admin and MediaMTX bodies (24) | Third-party contracts, already centralised in `RealmProbe` | None proposed |
| F5 | Domain/Application builders, e2e helpers, frontend DTO fixtures | The human's decision: one spec per layer | Later specs |
| F6 | The ~218 private helpers beyond the duplicated families in SC-003. Most have one file; 13 same-name families span two or more (plan, *Families left alone*) | Their bodies move to builders (SC-001). Their sends stay: the threshold governs new code and the named families, and does not mandate rewriting the rest (ADR-0162 §3) | None |
| F7 | 5 sliced `CreateVersion7()` names keep only their timestamp (§5.5). `IngestBackpressureIntegrationTests.cs:38` keeps 8 hex digits, which change about once a minute, so two such names made close together are equal | Changing the slice changes the names sent, so it is a behaviour change | Its own issue, if a test is seen to flake on it |

## 14. Judgement calls

- **[J1]** Body types and builders live in `Builders/<Context>/`, as ADR-0054 says. Setup helpers extend `Fixtures/*Requests`,
  as the brief says ("extend, not replace").
  - ADR-0054's sample uses `_name` fields. It predates the no-underscore rule (#2764), and CLAUDE.md wins.
- **[J2]** `LayoutRequests.RegisterCameraAsync` stays where it is, with its 53 calls. A camera *send* helper that takes a
  client is new, in `Fixtures/CameraRequests.cs`, owned by US1. The 25 copies use it only where §5.3's inventories match.
- **[J3]** The 9 hand-written PATCH strings are **migrated**, not held raw. Their shape is valid, and N2 covers the escaping and
  charset difference. `RenameCameraIntegrationTests.cs:262`'s "both members" body is valid in shape and stays a 400 by rule.
- **[J4]** The four files whose subject is a missing member are excluded whole, not site by site (§6.1): the three HTTP files
  mandated by specs, and the MQTT file. Whole files are simpler to verify. The cost is 2 setup bodies and 1 healthy MQTT
  payload held raw that could have been migrated.
- **[J5]** A namespace shard clause instead of one clause per pin class. `ci-shards/README.md` requires class membership and no
  category clause, and a namespace prefix is still class membership. The coverage job (`ci.yml:556-634`) compares sets, so it
  is satisfied. The plan may choose per-class clauses instead, at the cost of touching a shard file in every slice.
- **[J6]** Body-type member names mirror the server's wire names, for example `DeviceId` and `FabId`, even where ADR-0091 would
  otherwise say `Identifier`. They are a wire shape, which is the reasoning that exempts `Shared.Contracts` from §II.
- **[J7]** US5 runs right after US1 as an exact ratchet, not last. Two reasons:
  - A guard added last would arrive green, and a red story must be seen red.
  - A guard added last would leave the count free to grow for twelve slices.

  The cost is one allow-list edit per folder slice, in a file that slice already owns.
- **[J8]** The log is normalised at write time, not at comparison time.
  - What it buys: no token or secret leaves the runner, and the comparison is close to a plain diff.
  - What it costs: a new role needs both runs again, because the raw values were never kept.
- **[J9]** The comparison runs outside CI, at merge time, not as a CI job. A CI job would need another run's artifacts, and so
  more `ci.yml` than two lines. The lane runs it (§0). The plan chose Node over a .NET file-based program, because
  `scripts/` already holds artifact readers of this kind with `node --test` guards.

## 15. Assumptions

- **[ASSUMPTION A1]** `PostAsJsonAsync` and `JsonContent.Create` serialise with `JsonSerializerOptions.Web` when given no
  options, which is .NET's documented default. Every measured site passes none. Architecture.Tests' endpoint characterisations
  build the same options (`CameraRegisterEndpointCharacterisationTests.cs`, `WebOptions`).
- **[ASSUMPTION A2]** The base CI run that §5.4 cites will be chosen at phase 3 from `develop`'s latest green run. Phase 1
  read no CI artifacts and ran nothing, because Docker is down on this machine.
- **[ASSUMPTION A3]** Pins and US0's tests are Docker-free and carry `Category=FixtureLogic`, so they run in the backend job's
  step (`ci.yml:158-175`) within minutes. They also need shard membership, as `Fixtures/FixtureRetryPolicyTests` has in
  `shard-1.filter`, because the coverage job compares every listed test against the shards (`ci.yml:556-636`).
- **[ASSUMPTION A4]** The board gate is phase 3's: the feature-level issue goes on Project #13 then, not now.
- **[ASSUMPTION A5]** Requests are attributed to tests through an assembly-level `BeforeAfterTestAttribute`, which xUnit 2.9.3
  allows on assemblies (checked by reflection).
  - Not verified: whether a value it sets flows into the test as an `AsyncLocal`.
  - If it does not, a static marker is still sound, because the Aspire collection runs its tests one at a time
    (`Fixtures/AspireCollection.cs`).
  - `Before(MethodInfo)` gives no theory row, so rows are told apart by invocation order.
  - The plan verifies all three.
- **[ASSUMPTION A6]** The agent that runs the comparison can read both runs' artifacts with `gh run download`, within the
  14-day retention.
