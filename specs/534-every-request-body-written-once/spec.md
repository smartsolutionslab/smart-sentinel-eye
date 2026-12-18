# Spec 534: Integration tests write every request body once, typed, and show it unchanged

**Feature Branch**: `test/534-integration-request-builders` (cut from `develop` at `0258714e`, nothing stacked)

**Created**: 2026-12-18

**Status**: Draft for the Phase 1 gate. **Four `[NEEDS CLARIFICATION]` markers remain** (§11). Each one changes the
design, and each one carries a recommendation. Judgement calls are marked **[J1]**-**[J6]**, assumptions **[ASSUMPTION]**.

**Input**: "Refactor the unit, integration and e2e tests, and build helpers for test data." The human decided at the start:
this spec covers **`tests/Integration.Tests` only**; Domain/Application builders, e2e helpers and frontend fixtures each get
their own spec later. After gates 1-3 the slices run in the **autonomous lane** (ADR-0144).

**Lane for this document**: supervised (ADR-0037), Phase 1 only. No `plan.md`, no `tasks.md`.

**Phase 4a colour**: **characterisation**, for every slice of US1-US4. Test code is the code under change, so "the covering
tests pass unmodified" cannot hold literally. §5 defines the evidence that replaces it. US5 exists only if Q3 is answered yes,
and its guard is **red** (new behaviour: a build that passes today fails afterwards).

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

**New ADR needed**: **possibly. See Q4.** ADR-0054 covers the builders. Nothing covers where an integration **setup helper**
lives, when to extract one, or what it may assert. ADR-0162 decides exactly that for e2e. The lane will apply such rules about
ten times without supervision and may not write an ADR itself (ADR-0144).

**Latency budget (constitution §IV): N/A for all six legs.** No file under `src/`, `apps/` or `deploy/` changes. 14 integration
files time something and also send a request body (§6.5). FR-004 keeps their measured windows exactly as they are.

---

## 1. How this was measured

All figures are taken from `0258714e`, by reading only. Docker is down on this machine, so no test was run and the stack was
not booted. No `dotnet build` of the repo was attempted: `global.json` pins SDK `10.0.401` with `latestPatch`, and only
`10.0.300` and `11.0.x` are installed here.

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

This is the substance of **Q1**.

## 3. Goal

A test author writes a request body once, in a type the compiler checks, and sets up a common precondition in one line. The
suite sends **the same requests** and checks **the same things** as before, and the spec can show that rather than assert it.

## 4. User stories (test author's point of view)

Priorities follow dependency as well as value:
- US1 carries the equivalence harness that every later slice relies on;
- US2 needs US1's camera body;
- US3 is the fan-out;
- US4 is independent of the others.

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
- See §7 for the full procedure.

```gherkin
Scenario: a body from the builder sends what the anonymous body sent (happy path)
  Given GetCameraIntegrationTests.cs:122 registers with new { name, rtspUrl = $"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264" }
  When the site builds the same body with the camera body builder, passing the same two expressions
  Then the camera pin is green: the builder's JSON is wire-equivalent (§5.1) to the anonymous original
  And every test in the class reports Passed in the slice's CI trx
  And the file's assertion inventory is byte-identical to the base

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

```gherkin
Scenario: a hand-serialised payload is replaced by the shared one (happy path)
  Given OutageRecoveryIntegrationTests.cs:251 serialises { eventId, kind, occurredAt, payload = new { note } }
  When it uses the shared payload builder with the same values
  Then the serialised string is identical, member order included
```

### US5 (only if Q3 = yes): The end state cannot erode (Priority: P5)

A source guard fails the build when an anonymous object or a hand-written JSON string is sent as a body to one of our services,
outside the allow-list (FR-007 and the pins).
- It follows the existing source-guard pattern: `tests/Architecture.Tests/RepositorySource.cs` and
  `IntegrationTestAdminClientTests`, `RetiredSeededPasswordTests`, `LogTailCoverageTests`, which already scan
  `Integration.Tests`.
- **Red**: added before the last folder slice lands, it fails on the remaining sites.

## 5. Proving "behaviour-preserving": the evidence, not the assertion

The tests are what changes, so "the covering tests pass unmodified" (constitution §Testing) cannot apply literally. ADR-0162 §6
meets the same problem for e2e. The obligation is stated as four claims, each with its evidence.

### 5.1 The requests carry the same bodies: wire-equivalence pins

**Recommended mechanism.**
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

**Considered and not recommended as the primary proof: a recording `DelegatingHandler` on the fixture's clients**, comparing a
request log from a CI run of the base and of the slice. It would observe the real stack, but:
1. **Every log line differs between any two runs.** Bodies carry `Guid.NewGuid()`/`CreateVersion7()` names,
   `Random.Shared` addresses, `DateTimeOffset.UtcNow`, and server-assigned identifiers fed into later bodies. Masking them
   all also masks a real regression in exactly those members.
2. **Its reach is partial.** `ConfigureHttpClientDefaults(FixtureHttpClients.Configure)` (`AspireFixture.cs:356`) covers the
   factory clients. It does not cover:
   - the Keycloak client (`AspireFixture.Auth.cs:54-62`);
   - `StreamDistributionThrottleProbe` (`AspireFixture.cs:537-546`);
   - in-process gateway hosts (`ApiGateway/GatewayTestHost.cs`).
3. **It costs two full Docker runs per slice** (the integration and e2e jobs take twenty-plus minutes), and it needs a
   cross-run comparison step.
4. **It edits `Fixtures/FixtureHttpClients.cs`**, a contention file every slice depends on. It would become a foundational
   slice of its own.

**Q2** asks whether the human wants it anyway, as phase-5 evidence.

### 5.2 The tests check the same things: assertion inventory

Specs 137 and 227 used this, and it is reused unchanged: `specs/227-one-copy-of-the-failure-diagnosis/assertions.sh`.
- Every statement containing `.Should`, whitespace-collapsed, per migrated file, hashed. It is **byte-identical** before and
  after.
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
  (`ci.yml:458-493`). The base run's trx is cited for the same classes. Phase 1 read no CI artifacts. The plan names the
  base run.

**Assertion strength is preserved by construction:**
- no assertion statement may change (§5.2);
- a consolidated copy keeps an identical check inventory (§5.3);
- no test may disappear (§5.4).

A stronger assertion is also a behaviour change, and is out of scope like a weaker one.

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

That is **16 anonymous bodies and 2 strings**.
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

## 7. Independent end-to-end test procedure (per slice; US1 shown)

1. **Before, on the base commit**:
   - capture the assertion inventory of every file the slice will touch (§5.2);
   - capture `dotnet test tests/Integration.Tests --list-tests` (no Docker);
   - cite the base CI run's four trx for the slice's classes.
2. **Characterisation commit**: add the camera pins with row A only, and run them with
   `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders."`. They are
   green, and the output is quoted in the PR.
3. **Builder commit**: add row B. The pins are green, and row A's lines are unmodified (`git diff` shows additions only).
4. **Counterfactuals**, each observed and reverted:
   - **M1**: rename a body record member. The build fails at every site.
   - **M2**: change the builder's default `rtspUrl`. The pin goes red.
   - **M3**: drop a member. Red.
   - **M4**, in the first slice whose bodies carry a decimal (OverlayDesigner): write `0.50m` for `0.5m` in the builder. Red.
   - **M5**: send `null` for an absent `PatchCamera` member. Red.
5. **Migration commits**: re-extract the assertion inventory (identical) and the test list (identical).
6. **CI**: every class in `CameraCatalog/` reports `Passed` in the four trx of the slice head.
7. **Re-count**: the syntax walk finds **0** anonymous camera bodies and **0** hand-written camera strings in `CameraCatalog/`.

## 8. ADR-0109: keeping slices disjoint

**Contention files** in this work:
- `tests/Integration.Tests/Fixtures/*`: the fixture and the four `*Requests` helpers, used by every folder;
- `tests/Integration.Tests/ci-shards/shard-*.filter`: any new test class;
- `tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj`: only if Q1 = server DTOs;
- `tests/Architecture.Tests/*`: only if Q3 = yes.

**Rules:**
1. **US1's first slice is the foundation and runs alone.** It creates:
   - `tests/Integration.Tests/Builders/` (ADR-0054's location);
   - the canonical comparer and the pin base;
   - **one** shard clause, `FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders.`, added once to one shard file.
     Every later pin class lands in that namespace without touching a filter again **[J5]**.
2. **After it, a slice owns:**
   - new files under `Builders/<Context>/` for the contexts whose bodies it introduces;
   - `tests/Integration.Tests/<Folder>/**` for the one test folder it migrates.

   Builders are new files, so two parallel slices never edit the same builder.
3. **Each `Fixtures/*Requests.cs` file has one owning slice per batch**:
   - `LayoutRequests.cs`: US1, then US2, serially;
   - `OverlayRequests.cs`: the OverlayDesigner slice;
   - `VariableRequests.cs`: the SystemVariables slice;
   - `RuleRequests.cs` builds no body and is not touched;
   - `PlantFloor.cs`: US4.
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

A plausible order, for the plan to confirm:
1. US1, then US2, serially.
2. In parallel `[P]`: OverlayDesigner, StreamDistribution with ApiGateway, and EventIngestion.
3. In parallel `[P]`: Identity and SystemVariables.
4. Automation.
5. A sweep of ServiceDefaults, AuditObservability and the `Fixtures/` test classes.
6. US4 at any point after the foundation. US5 last.

## 9. Requirements

- **FR-001**: Each of the 24 body-bearing endpoints of our services gets **one body type and one hand-written fluent builder**
  with defaults (ADR-0054), under `tests/Integration.Tests/Builders/<Context>/`. The body type's member names are the wire
  names. What the type is depends on Q1.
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
- **FR-005**: Assertions are unchanged.
  - The assertion inventory of every migrated file is byte-identical (§5.2).
  - A helper copy is replaced by a shared helper only when its request sequence and check inventory equal the helper's
    (§5.3). Otherwise the site keeps its own check.
  - No check is loosened or tightened.
- **FR-006**: The discovered test list is identical, apart from the new pins. No test class is renamed: shard filters key on
  class names. No test is deleted or skipped, and no test gains a trait.
- **FR-007**: The raw set (§6.1: 16 anonymous bodies, 2 strings) is not edited by any slice.
- **FR-008**: Shared setup helpers are added only for a multi-step setup that has **a second caller in a different file**.
  ADR-0162 §3's threshold applies by analogy (Q4). They **extend** the existing `Fixtures/*Requests` classes rather than
  replace them. Existing public signatures and their call sites stay. `LayoutRequests.RegisterCameraAsync` keeps its 53 calls
  and builds its body through the camera builder **[J2]**.
- **FR-009**: The 12 hand-serialised MQTT payloads go through one payload builder beside `PlantFloor.Payload`. It produces
  **exactly** the same string, member order included (US4).
- **FR-010**: Non-goals, each a blocked outcome if violated:
  - no change under `src/`, `apps/`, `deploy/` or `.github/`, and none to `Directory.Packages.props` or `global.json`;
  - no new package (no AutoFixture, Bogus or snapshot library), no Testcontainers, and no new test project;
  - no change to how the fixture boots or to its clients' resilience;
  - no fix of any defect found on the way: F1 and F2 are follow-ups.
- **FR-011**: Each slice owns exactly the files §8 assigns it. The shard filter is touched once, by the foundation slice.
- **FR-012**: Every slice is phase-4a **characterisation**. The PR quotes:
  - the row-A pins passing on the base;
  - the identical assertion inventory and test list;
  - the counterfactuals;
  - the CI trx outcomes for the migrated classes at both ends.
  If Q3 = yes, US5's guard is **red** and is quoted failing before the last sites move.

## 10. Success criteria

- **SC-001**: Anonymous request bodies to our services outside `Builders/` go from **359 → 16**. All 16 are the raw set, by
  `file:line`. Hand-written JSON strings to our services go from **11 → 2**.
- **SC-002**: Every wire member name of our 24 endpoints is written **once** in a body type. Elsewhere it appears only in a
  pin's row A or in the raw set. US1 and US2 measure this per slice; US5 enforces it if chosen.
- **SC-003**: Duplicated families go to **0** private copies:
  - 25 camera-registration helpers: bodies always; sends only where the inventories match (§5.3);
  - 4 `PublishedLayoutAsync` and `CreateAndPublishAsync`;
  - 4 one-tile layout bodies;
  - 6 `SampleLabelBody` and 2 near-copies;
  - 3 `CreateWallAsync`, 8 `EnrollKioskAsync`, 10 `RegisterDeviceAsync`;
  - 5 `DefineVariableAsync`, 3 `DefineAsync`, 2 `DefineNumberAsync`;
  - 5 `IngestManualAsync` and 3 manual `Body(kind)`;
  - 12 MQTT payloads.
  Where a copy's checks differ, its call site keeps them. The per-copy table is in the plan.
- **SC-004**: At most 61 pins, all green. Counterfactuals M1-M5 each turn the build or a pin red.
- **SC-005**: For every slice:
  - the assertion inventory is byte-identical;
  - the test list is identical, plus pins;
  - every test in the migrated classes reports `Passed` in the slice head's four trx, as it did in the base run's.
- **SC-006**: `git diff --stat` across all slices touches only `tests/Integration.Tests/**` and `specs/534-*/**`. If Q3 = yes,
  also `tests/Architecture.Tests/<one new guard file>`.
- **SC-007**: "A published layout" goes from about 20 lines per copy to one call. "A camera body" goes from 4-5 lines to one
  builder expression.

## 11. Open questions for the human (gate 1)

- **Q1** [NEEDS CLARIFICATION: Which type do the builders build?
  - **(a) Test-local wire records** in `tests/Integration.Tests/Builders/<Context>/` (**recommended**). A test-side misspelling
    fails to compile. The suite remains an independent statement of the wire shape, as the TypeScript clients are
    (`apps/shared/src/api/cameras.api.ts:32`). No new project reference, and no coupling to Domain through ADR-0069's
    `Deconstruct`. A server-side rename is still caught at run time, as today: loudly for a required member, silently for an
    optional one.
  - **(b) The services' own `src/<Context>/Api/Requests/*` DTOs.** This adds nine `Microsoft.NET.Sdk.Web` project references to
    Integration.Tests, and two `EditDraftRequest` types collide. A server-side rename compiles and the tests follow it, so the
    suite stops detecting a wire break that would break management-web or kiosk-web.
  - **(c) Move the request DTOs into `Shared.Contracts`.** A production change, excluded by FR-010, and it would need an ADR.]
- **Q2** [NEEDS CLARIFICATION: Is §5's evidence enough, or should every slice also carry stack-level evidence? §5's evidence
  is Docker-free wire-equivalence pins, the assertion inventory, the test list, and CI trx at both ends. The stack-level
  option is a recording handler on the fixture's clients, with a normalised request log compared across a CI run of the base
  and of the slice. **Recommended: §5 is enough.** The recording handler's comparison is noisy by construction, and it does
  not reach the Keycloak, throttle-probe and in-process clients (§5.1). It would add a foundational slice that edits
  `Fixtures/FixtureHttpClients.cs` and two full CI runs per slice. Choosing it adds that slice before US1.]
- **Q3** [NEEDS CLARIFICATION: Should the end state be enforced? US5 would be a source guard in `Architecture.Tests`, following
  `RepositorySource`, that fails when a new anonymous object or hand-written JSON string is sent as a body to one of our
  services outside the allow-list. **Recommended: yes.** Without it the count grows back. `PlantFloor.cs:20-25` recorded five
  copies and left them, and there are now twelve, which is the advisory-rule pattern CLAUDE.md describes. Choosing it adds
  US5 (red) and one file outside Integration.Tests, slightly beyond "Integration.Tests only".]
- **Q4** [NEEDS CLARIFICATION: Should the integration-test helper rules be recorded as an ADR **before** the lane starts?
  ADR-0162 is their e2e counterpart. The rules:
  - where body types, builders and setup helpers live: `Builders/<Context>/` for bodies, the existing `Fixtures/*Requests`
    for setup;
  - extraction at a second caller in another file;
  - a shared helper asserts only what every copy it replaces asserted.
  **Recommended: yes, a short ADR.** The lane applies these rules about ten times unsupervised, may not write an ADR itself
  (ADR-0144), and ADR-0054 decides only the builders. The alternative is to state the rules in this spec's `plan.md` alone,
  which binds this feature but not the next integration test someone writes.]

## 12. Out of scope (recorded, not absorbed)

| # | Item | Why not here | Follow-up |
|---|---|---|---|
| F1 | `AnonymousIngestIsRefusedTests.cs:55` sends `source`, which the DTO never had | Removing it changes the bytes sent, so it is a behaviour change | Its own small issue after this feature |
| F2 | CLAUDE.md:282 says `Shared.Contracts` holds HTTP DTOs | Documentation drift, and not a test change | Doc issue |
| F3 | Typing `LayoutRequests.PatchAsync`/`OverlayRequests.PatchAsync`'s `object body` parameter | Changes 16 call sites' signatures for no wire difference | After US3, if wanted |
| F4 | Keycloak-admin and MediaMTX bodies (24) | Third-party contracts, already centralised in `RealmProbe` | None proposed |
| F5 | Domain/Application builders, e2e helpers, frontend DTO fixtures | The human's decision: one spec per layer | Later specs |
| F6 | The ~218 private helpers beyond the duplicated families in SC-003 | Below the second-caller threshold, which is their file's business (ADR-0162 §3 by analogy) | None |

## 13. Judgement calls

- **[J1]** Body types and builders live in `Builders/<Context>/`, as ADR-0054 says. Setup helpers extend `Fixtures/*Requests`,
  as the brief says ("extend, not replace").
  - ADR-0054's sample uses `_name` fields. It predates the no-underscore rule (#2764), and CLAUDE.md wins.
- **[J2]** `LayoutRequests.RegisterCameraAsync` stays where it is, with its 53 calls. A camera *send* helper that takes a
  client is new, in `Fixtures/CameraRequests.cs`, owned by US1. The 25 copies use it only where §5.3's inventories match.
- **[J3]** The 9 hand-written PATCH strings are **migrated**, not held raw. Their shape is valid, and N2 covers the escaping and
  charset difference. `RenameCameraIntegrationTests.cs:262`'s "both members" body is valid in shape and stays a 400 by rule.
- **[J4]** Whole-file exclusion for the three spec-mandated raw files (§6.1), rather than site by site, because it is simpler
  to verify. It holds 2 setup bodies raw that could have been migrated.
- **[J5]** A namespace shard clause instead of one clause per pin class. `ci-shards/README.md` requires class membership and no
  category clause, and a namespace prefix is still class membership. The coverage job (`ci.yml:556-634`) compares sets, so it
  is satisfied. The plan may choose per-class clauses instead, at the cost of touching a shard file in every slice.
- **[J6]** Body-type member names mirror the server's wire names, for example `DeviceId` and `FabId`, even where ADR-0091 would
  otherwise say `Identifier`. They are a wire shape, which is the reasoning that exempts `Shared.Contracts` from §II.

## 14. Assumptions

- **[ASSUMPTION A1]** `PostAsJsonAsync` and `JsonContent.Create` serialise with `JsonSerializerOptions.Web` when given no
  options, which is .NET's documented default. Every measured site passes none. Architecture.Tests' endpoint characterisations
  build the same options (`CameraRegisterEndpointCharacterisationTests.cs`, `WebOptions`).
- **[ASSUMPTION A2]** The base CI run that §5.4 cites will be chosen at phase 3 from `develop`'s latest green run. Phase 1
  read no CI artifacts and ran nothing, because Docker is down on this machine.
- **[ASSUMPTION A3]** Pins run in the integration shards like `Fixtures/FixtureRetryPolicyTests` does: Docker-free classes,
  outside the Aspire collection, in a Docker job. They cost milliseconds there and can be run locally on their own.
- **[ASSUMPTION A4]** The board gate is phase 3's: the feature-level issue goes on Project #13 then, not now.
