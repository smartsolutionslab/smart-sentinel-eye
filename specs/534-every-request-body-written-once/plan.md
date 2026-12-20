# Implementation Plan: Integration tests write every request body once, typed, and show it unchanged

**Spec**: [spec.md](./spec.md) | **Issue**: none yet; phase 3 files the feature issue (Project #13) and one per slice |
**Branch**: `test/534-integration-request-builders` (from `0258714e`) | **ADR**: ADR-0195, Accepted at gate 2

## Summary

The feature runs as **12 slices** in the autonomous lane, after ADR-0195 is Accepted:
- **S0 (US0)** adds a request recorder to the fixture's clients and a comparison program;
- **S1 (US1)** lays the pin harness and types the camera bodies;
- **S2 (US5)** adds the ratchet guard;
- **S3 (US2)** types layouts and walls and adds the shared layout helpers;
- **S4-S10 (US3)** fan out by test folder;
- **S11 (US4)** types the MQTT payloads last.

Each slice owns a disjoint set of files (ADR-0109), and the table in *Slices* names them.

**Every slice that moves a request body merges on two conditions: a green `verdict`, then a clean request-log comparison
that the lane runs itself** (decided on 2026-12-19). A comparison that is not clean blocks the slice with its diff.

Nothing under `src/`, `apps/` or `deploy/` changes. Latency: N/A for all six legs (spec header).

## Technical context

- **Code under change**: `tests/Integration.Tests` (C#, .NET 10, xUnit 2.9.3, Shouldly). Also:
  - `tests/Architecture.Tests` (US5's guard);
  - `scripts/` (the comparison program, Node `^22.22.2 || ^24.15.0 || >=26.0.0`, `package.json:8`);
  - two lines of `.github/workflows/ci.yml`.
- **No new package and no new project.** There is no project reference to any `Api` project (spec Q1 = (a)).
- **Seams reused, unchanged in shape**:
  - `FixtureHttpClients.Configure` (`Fixtures/FixtureHttpClients.cs:20-29`), which `AspireFixture.cs:356` applies to every
    client through `ConfigureHttpClientDefaults`. The recorder goes in ahead of `AddStandardResilienceHandler` (`:28`), so
    it is the outermost handler.
  - `HandlerDeconstructionScanner.Scan(IReadOnlyDictionary<string, string>)` and `RepositorySource`
    (`tests/Architecture.Tests`), the pattern for a text scanner with sample-source tests. US5 follows it.
  - The `(RelativePath, Match, Reason)` allow-list tuples of `KioskButtonPrimitiveTests.cs:34`. US5's allow-lists use
    `(RelativePath, Count, Reason)`.
  - `scripts/render-leg-check.mjs`, which reads a directory of downloaded shard artifacts, exits non-zero on a regression and
    has a `node --test` guard. The comparison program follows it.
  - `specs/227-one-copy-of-the-failure-diagnosis/assertions.sh`, the assertion inventory. It is copied and extended, not
    edited (*Phase-4a evidence*).
- **CI facts the plan rests on** (read at `0258714e`):
  - `integration-test-results-<n>-of-4` holds `tests/Integration.Tests/TestResults/integration.trx`. This was checked by
    downloading run 50392009392, the green `develop` push run of `0258714e`, whose artifacts expire on 2027-01-01.
  - The trx names a test by `TestMethod className` plus `name`, with outcome `Passed`. The suite has 76 `[Theory]`
    attributes and no `DisplayName`.
  - Every push to `develop` runs everything (ADR-0194 §1). A PR that changes `tests/Integration.Tests` reaches that project,
    so all four shards run (ADR-0194 §2). The comparison refuses a run that lacks four logs, so it does not depend on this.
  - A newer push cancels an older run of the same ref (`ci.yml:21-23`), and artifacts are kept for 14 days (`:496`).
  - `pnpm test:guards` runs `scripts/**/*.test.mjs` in the backend job in every bucket (`ci.yml:188-190`).

## Constitution and ADR check

| Gate | Status |
|---|---|
| §II, §III | N/A for the domain. The wire records are test-local and carry primitives. That is their purpose, and the reasoning that exempts `Shared.Contracts` (spec J6). `PrimitiveBoundaryTests` scans domain models only. No project reference is added, so NetArchTest is unaffected. |
| §IV | N/A, all six legs. The recorder runs in the test process. It serialises one in-memory copy of each JSON body on the request path, measured in S0's phase 5 (*Risks*, R6). |
| §V | Spec 534. Its ADR is ADR-0195, which has to be Accepted before any slice is enrolled. |
| §VI | Unchanged. No new resource, and the fixture boots as before (ADR-0103). |
| §VIII | The log is a CI artifact that every repository reader can read. Roles R4-R6 keep raw tokens, secrets and keys out of it, and S0 proves that with red tests. |
| §Testing, two colours | Declared per slice (*Phase-4a evidence*). New tooling is red: S0, S2, and S1's comparer. Every migration is characterisation, backed by the §5 evidence. |
| ADR-0054 | Applied and not restated: hand-written fluent builders with defaults, under `Builders/`. |
| ADR-0052, ADR-0053 | xUnit, Shouldly and sentence-style names. No test is renamed (FR-006). |
| ADR-0109 | Disjoint files per slice, and the contention files named (*Slices*). |
| ADR-0113, ADR-0142, ADR-0143 | `If-Match`, `Idempotency-Key` and retry policy are preserved, and the log records them. The recorder sits outside the retries, so it records one entry per request the test made. |
| ADR-0144 | The ADR is written here, in the supervised lane. The merge condition is stricter than green and never weaker. A role or noise entry never lands in the PR it would clear. |
| ADR-0162 | The counterpart for e2e, with the same evidence shape. ADR-0195 mirrors it. |
| ADR-0194 | The `verdict` stays the green condition, and a red `develop` still stops the lane's merges. The comparison is an extra condition read after the `verdict`. |
| ADR-0036, ADR-0087, ADR-0030 | No fix is folded in (F1, F7). Every commit builds on its own. Conventional Commits. |

## Bounded context, layers and messaging

- **Bounded context**: none changes. Test code only.
- **Messaging**: none changes. The MQTT payloads US4 types are what the test publishes, and they are byte-identical.
- **Boundary rules**: the test project still references no `Api` project. The wire records copy wire names, not types.

## The artefacts and their invariants

| Artefact | Where | Invariant |
|---|---|---|
| Wire record | `Builders/<Context>/<Name>Body.cs` | One per body-bearing endpoint, plus nested records. Every member of the server's request record, named as on the wire. `internal sealed record`. |
| Builder | `Builders/<Context>/<Name>BodyBuilder.cs` | Pure (FR-002). **Write-once**: complete when created, with defaults taken from all sites suite-wide. A later slice that needs one changed is blocked (D6). |
| Wire rules | `Builders/<Context>/<Name>Body.wire.json` | The members where absent equals null (N3) and the `JsonElement` members kept verbatim, for one endpoint. Both proofs read it. With no file, an endpoint gets neither allowance. |
| Pin | `Builders/<Context>/<Name><Shape>PinTests.cs` | One class per (endpoint, shape), `FixtureLogic`. Row A is verbatim from a cited `file:line` and never edited. Never edited after its slice. |
| Request-log entry | CI artifact, one JSON line | No raw token, secret, key or identifier. Each role is numbered by first appearance within its test. |
| Noise-register entry | `Fixtures/RequestLog/noise-register.json` | Per test, with one class from a closed set, and the two run ids of the same-commit control that showed it. |
| Allow-list entry | `tests/Architecture.Tests/IntegrationRequestBodyAllowList.<Folder>.cs` | An exact count per file, plus a reason. |

## Decisions this plan makes, and why each is not architecture

ADR-0195 decides the rules, and these are how they are carried out.

| # | Decision | Why |
|---|---|---|
| D1 | **The comparison program is `scripts/request-log-compare.mjs`.** It is in the repository and run outside CI, by the lane and by any human who merges. Its self-tests run in CI through `test:guards`. | In-repo, because a human merging by hand needs the same program, and because it reads committed inputs (the wire rules and the noise register) that version with the tests. In `scripts/`, because the `test:guards` glob does not reach `.claude/`. Node rather than a .NET file-based program (spec J9): `render-leg-check.mjs` and `e2e-assertion-inventory.mjs` already read CI artifacts this way, Node needs no build per run, and the repository already requires Node. Outside CI, because it needs another run's artifacts (J9). |
| D2 | Exit codes: **0** clean, **1** different, **2** incomplete. | The lane acts differently on each (*The merge condition*). |
| D3 | Each test's lines are appended in the scope attribute's `After()`, not when the fixture is disposed. | No `AspireFixture.cs` edit. A hang loses one test's lines, not the shard's. The write happens after the test's last request. |
| D4 | The recorder is installed only when `INTEGRATION_REQUEST_LOG` names a file. | Local and Docker-free runs keep exactly today's pipeline, so `FixtureRetryPolicyTests` exercises the unchanged chain. |
| D5 | Wire rules are kept **per body type**, not per context. | Each file is written once, by the slice that creates the body type, so no two slices edit one. |
| D6 | **Builders are write-once.** The slice that first migrates a site of an endpoint creates its builder complete. That slice may be another context's. | It breaks every cycle (*Cross-context sites*) by order, without one slice editing another's folder. It also keeps every builder off the contention list. |
| D7 | A family's shared helper is created by the slice that holds the family's **first copy**, in slice order. | The same reasoning, applied to setup helpers. `EnrollKioskAsync` goes to S3, for example. |
| D8 | Two namespace clauses, one per slice: S0 adds `Fixtures.RequestLog.` and S1 adds `Builders.`. | Spec J5. Later slices then never touch a shard filter. |
| D9 | In the reach of a test CI never runs, a slice only replaces a body expression. | The request log cannot see those tests (*Tests CI never runs*). Decided at gate 2 (Q3). |
| D10 | Before comparing, the slice is rebased onto `develop`'s tip, and its base is that tip's full run. | The PR run tests the merge commit. With the parent equal to the tip, the merge commit's tree is the head's, and the base run is one that exists anyway. |

## The merge condition (decided 2026-12-19)

**Applies to** S1 and S3-S11, every slice that moves a request body. S0 is proved by its control instead (*S0*), and S2
changes no Integration.Tests file and merges on green.

**On each slice's issue**, written at phase 3. The issue also carries the label `merge:request-log` (gate 2, Q1):

> **Merge condition (ADR-0195; spec 534 FR-014).** When `verdict` is green on the head SHA, run
> `node scripts/request-log-compare.mjs --pr <PR> --out <dir>` and post its summary on the PR.
> - **Exit 0**: merge as usual.
> - **Exit 1**: do not merge. Comment the summary and `<dir>/diff.txt` on this issue, add `agent:blocked`, and move the card
>   to Todo. Do not retry: a difference is evidence that behaviour moved, and no rule may be adjusted to clear it.
> - **Exit 2**: complete the input it names once, then run it again. Rebase onto `develop`, or wait for or dispatch the base
>   run. A second exit 2 → `agent:blocked` with both outputs.

**What `--pr` does**:
1. It fetches the PR's head and `develop`. The slice's **parent** is `develop`'s tip, which the slice must be rebased onto:
   if the merge base of the head and `origin/develop` is not that tip, it exits 2 with "rebase first". The parent is not
   the head's first parent, because a slice has several commits.
   - If the slice changes `tests/Integration.Tests/Fixtures/RequestLog/**` or `scripts/request-log-*.mjs`, it exits 1
     without comparing, naming the files (ADR-0195 §7: a rule never lands in the PR it would clear). Wire files stay the
     slice's own (D5).
2. It takes as **the slice run** the latest successful `pull_request` run of `ci.yml` for the head, or a `workflow_dispatch`
   run of the head, that has all four `integration-test-results-*` artifacts. With neither, it exits 2: dispatch a full run
   of the head.
3. It takes a successful full run of the parent as **the base run**: one whose head is the parent and whose four
   `integration-test-results-*` artifacts exist and have not expired. That is a `push` or `schedule` run on `develop`, or a
   `workflow_dispatch` run of the parent's SHA (below). With none, it dispatches one.
4. It downloads both runs' four artifacts into a fresh directory under `--out`. Where a re-run left several artifacts of one
   name, it takes the newest, and the summary names the artifact ids it used.
5. It compares them and prints the summary. Its first line names both run ids.

`--runs <base-run> <slice-run>` skips steps 1-3, and `<base-dir> <slice-dir>` skips steps 1-4.

**A missing base run** (cancelled by a later push, or expired) is dispatched:
1. `git push origin <parent>:refs/heads/ci-base/534-<PR>`;
2. `gh workflow run ci.yml --ref ci-base/534-<PR>`, then accept only a `workflow_dispatch` run on that branch whose head is
   the parent and that started after the dispatch. It polls every `REQUEST_LOG_POLL_MILLISECONDS` (15 s) at most
   `REQUEST_LOG_POLL_LIMIT` (40) times, then exits 2 naming the branch;
3. once its artifacts are downloaded, delete the branch.

A dispatch is a full run (ADR-0194 §1), and its concurrency group is its own.

**The lane's brief must say this before S1 is enrolled.** `.claude/commands/next-issue.md` §7 says "Green → merge
immediately … do not ask" (`:280-293`), and an orchestrator following it would merge on green. The change is one paragraph:
an issue labelled `merge:request-log` merges only when the comparison exits 0, and is handled as above otherwise. It lands
in this branch with ADR-0195's acceptance (gate 2, Q1), together with a pointer from `deliver-board.md`, which restates the
green rule twice. `CLAUDE.md` restates it too, and is left to the human.

## Slices

### Order and dependencies

```text
ADR-0195 Accepted, brief amended (Q1)
  └─ S0  US0  recorder + comparison program ............ alone (supervised, Q2)
      └─ post-merge control clean
          └─ S1  US1  pin harness + cameras ............ alone
              └─ S2  US5  the guard .................... alone
                  └─ S3  US2  layouts and walls ........ alone
                      ├─ S4 [P] OverlayDesigner/ ┐
                      ├─ S5 [P] StreamDistribution/ + ApiGateway/   batch A
                      └─ S6 [P] EventIngestion/  ┘
                          ├─ S7 [P] Identity/        ┐ batch B (S7 needs S5, S6; S8 needs S4)
                          └─ S8 [P] SystemVariables/ ┘
                              └─ S9  Automation/
                                  └─ S10 sweep: ServiceDefaults/, AuditObservability/, Fixtures/ test classes
                                      └─ S11 US4  MQTT payloads
```

S5 and S6 depend on no file of S3. They are held behind it so that the fan-out starts from two worked examples, the second
of them a consolidated helper with its §5.3 inventories and deliberate break. Batch A has three slices, which is the lane's
cap on parked PRs. Every merge restarts the comparison of the others (spec §5.5).

### Files owned, colour, dependencies

Paths are under `tests/Integration.Tests/` unless they start with `tests/`, `specs/`, `scripts/` or `.github/`. "Allow-list
X" means `tests/Architecture.Tests/IntegrationRequestBodyAllowList.X.cs`.

| Slice | Files owned | Colour | Depends on |
|---|---|---|---|
| **S0** US0 | `Fixtures/FixtureHttpClients.cs`; new `Fixtures/RequestLog/**` (recorder, roles, scope attribute, sink, their tests, `noise-register.json`); one clause in one `ci-shards/shard-<k>.filter`, and `ci-shards/README.md`; **`.github/workflows/ci.yml`, two lines**; `scripts/request-log-compare.mjs`, `scripts/request-log-compare.test.mjs`, `scripts/fixtures/request-log/**` | **red** | ADR-0195 Accepted; Q1 |
| **S1** US1 | new `Builders/WireEquivalence/**` (canonical comparer, pin helper, wire-rules reader, their tests); `Builders/CameraCatalog/**`; one clause in one shard filter; `CameraCatalog/**`; `Fixtures/LayoutRequests.cs` (the `RegisterCameraAsync` body only); new `Fixtures/CameraRequests.cs`; `specs/534-*/assertions.sh` | **characterisation**; its comparer red | S0 merged, post-merge control clean |
| **S2** US5 | `tests/Architecture.Tests/IntegrationRequestBodyScanner.cs`, `IntegrationRequestBodyTests.cs`, and the 15 allow-list files (14 folders and the project root) | **red** | S1 |
| **S3** US2 | `Builders/LayoutComposition/**`; `Builders/OverlayDesigner/CreateOverlay*`, `OverlayElement*`; `Builders/Identity/EnrollKiosk*`; `LayoutComposition/**` except the raw file; `Fixtures/LayoutRequests.cs`; new `Fixtures/IdentityRequests.cs`; allow-list LayoutComposition | char. | S2 |
| **S4** [P] | `Builders/OverlayDesigner/EditOverlayDraft*`, and new pins for overlay shapes S3 did not pin; `OverlayDesigner/**` except `OverlayGeometryValidationIntegrationTests.cs:170`; `Fixtures/OverlayRequests.cs`; allow-lists OverlayDesigner, **Fixtures** | char. | S3 |
| **S5** [P] | `Builders/StreamDistribution/**`; `StreamDistribution/**`; `ApiGateway/**`; allow-lists StreamDistribution, ApiGateway | char. | S3 (order only) |
| **S6** [P] | `Builders/EventIngestion/**` (six endpoints); `Builders/Identity/RotateWebhookIntegration*`; `EventIngestion/**` except the raw files, `AnonymousIngestIsRefusedTests.cs:55` and **every MQTT payload line**; new `Fixtures/EventRequests.cs`; allow-list EventIngestion | char. | S3 (order only) |
| **S7** [P] | `Builders/Identity/RegisterDevice*`; `Builders/Automation/CreateRule*`; `Identity/**` except the raw file; `Fixtures/IdentityRequests.cs`; allow-list Identity | char. | S5, S6 |
| **S8** [P] | `Builders/SystemVariables/**`; `SystemVariables/**`; `Fixtures/VariableRequests.cs`; allow-lists SystemVariables, **Fixtures** | char. | S4 |
| **S9** | `Builders/Automation/DryRunRule*`; `Automation/**` except the MQTT payload line; allow-list Automation | char. | S7, S8 |
| **S10** | `ServiceDefaults/**`; `AuditObservability/**`; `Fixtures/LogTailDeliversIntegrationTests.cs`; allow-lists ServiceDefaults, AuditObservability, **Fixtures** | char. | S9 |
| **S11** US4 | `Builders/EventIngestion/PlantEventPayload*`; `Fixtures/PlantFloor.cs`; the 10 MQTT payload sites in `EventIngestion/**` and `Automation/FirstEventSplitTests.cs:123`; allow-lists EventIngestion, Automation, **Fixtures** | char. | S10 |

**Disjointness, checked per batch**:
- In batch A, S4, S5 and S6 share no file:
  - their builders sit in different files (S6's rotation record is a new file in `Builders/Identity/`, beside S3's);
  - only S4 edits a `Fixtures/` file and the Fixtures allow-list;
  - S6's `Fixtures/EventRequests.cs` is new and holds no anonymous object, so it needs no allow-list entry.
- In batch B, S7 and S8 share no file. Only S8 edits the Fixtures allow-list, and only S7 edits `Fixtures/IdentityRequests.cs`.
- The Fixtures allow-list (bold) has four owners once S2 creates it, all serial: S4, S8, S10 and S11. S1 edits
  `LayoutRequests.cs` before the list exists, so S2 records the count S1 left.

**Contention files and their holders**:
- `ci.yml`: S0 only.
- `Fixtures/FixtureHttpClients.cs` and `Fixtures/RequestLog/**`: S0 only.
- `ci-shards/*.filter`: S0 and S1, once each.
- `Fixtures/LayoutRequests.cs`: S1, then S3.
- `OverlayRequests.cs`: S4.
- `VariableRequests.cs`: S8.
- `PlantFloor.cs`: S11.
- `RuleRequests.cs`: nobody.
- `AspireFixture*.cs`: nobody.

### Cross-context sites, and where each cycle breaks (D6, D7)

The folder × context matrix (spec §8) has cycles. With write-once builders created by the first slice that needs them, each
cycle breaks by order:

| Site | Folder slice | Builder it needs | Created by |
|---|---|---|---|
| `LayoutComposition/OverlayFrameFabScopingIntegrationTests.cs:154` | S3 | `POST /overlays`, label shape | **S3** (the record is complete; S4 adds pins) |
| `LayoutComposition/WallEndpointsTests.cs:493` (`EnrollKioskAsync`) | S3 | `POST /kiosks/enroll`, and the family helper | **S3** (`Builders/Identity/EnrollKiosk*`, `Fixtures/IdentityRequests.cs`) |
| `EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs:157` | S6 | `POST /webhook-integrations/{name}/rotate` | **S6** |
| `Identity/FabGroupClaimIntegrationTests.cs:104` | S7 | `POST /rules` | **S7** (S9 adds pins) |

Every other cross-context site falls after its builder's slice. The shape analysis found **no (endpoint, shape) pair whose
first pin would fall to two slices of one batch**. So no two parallel slices create the same pin file.

**Builder creators**: S1 cameras (2); S3 layouts and walls (5), overlay create (1), kiosk enrol (1); S4 overlay draft (1); S5
streams (2); S6 events (6), rotation (1); S7 device (1), rule create (1); S8 variables (2); S9 dry run (1). That is the 24
endpoints. S11 adds the MQTT payload record.

## Design per slice

### S0 (US0): the recorder and the comparison program

**Recorder** (`Fixtures/RequestLog/`):
- **Installation.** `FixtureHttpClients.Configure` gains an overload that takes the sink. The existing
  `Configure(IHttpClientBuilder)` calls it with the sink resolved from `INTEGRATION_REQUEST_LOG`, or none (D4). The recorder
  handler is added **before** `AddStandardResilienceHandler`, which makes it outermost.
- **Attribution.** `[assembly: RecordRequestsPerTest]` is a `BeforeAfterTestAttribute`. `Before(MethodInfo)` sets an
  `AsyncLocal` scope holding the method's full name and its invocation number within the process. `After` appends the test's
  lines and clears the scope.
  - Requests with no scope are counted. The count goes on the next test's end line.
  - Those requests include test-class constructors, `InitializeAsync` and `DisposeAsync`. Measured on `690dd867`: 6 test
    lifecycle methods send requests (`GET` warm-ups, and archive and delete calls with no body in teardown), and none sends
    an own-service body. The fixture sends more: CI run 50531103189 counted 696 unscoped requests on 108 end lines, most on
    the first StreamDistribution test of each shard (residual R-5).
- **Target.** The target is resolved in `After()`, from the request's authority against the allocated endpoints of the
  `DistributedApplicationModel` in the app's container. An authority no resource owns is written as its host, never its
  port.
- **Body.**
  - A `JsonContent` writes itself into a copy (`CopyToAsync`) on the path, which takes a snapshot of the bytes its own
    serialiser options produce, so a content built with other options is logged as sent. Roles are applied in `After()`.
  - Content that is already buffered (`StringContent`, `ByteArrayContent`) is read. Anything else is recorded as its type and
    length.
  - Nothing is consumed (FR-013).
- **Roles** R1-R7 are applied in this order:
  1. R4 and R5 on `Authorization`;
  2. R6 on `Idempotency-Key`;
  3. in every string, in turn: R3 instants, R1 Guids, R2 hex runs of 8 or more, then R7.

  Each role keeps one counter per test.
- **Line format**, keys sorted: `test`, `invocation`, `seq`, `target`, `method`, `path`, `query`, `headers` (lower-cased
  names, minus the transport list in spec §5.5), `contentType` (media type only) and `body`, then one `end` line per test.

**ci.yml, the two lines** (S0 owns them, FR-010):
- In the `Run integration tests` script (`:453`), before `dotnet test`:
  `export INTEGRATION_REQUEST_LOG="$GITHUB_WORKSPACE/tests/Integration.Tests/TestResults/request-log/shard-${{ matrix.shard }}.jsonl"`.
- In the upload `path:` list (`:493-495`): `**/TestResults/request-log/*.jsonl`.

No `--filter` line is touched, so `IntegrationTestSelectionTests` parses the same values.

**The comparison program** (`scripts/request-log-compare.mjs`, D1):
- **Inputs.** Two directories, each holding `integration-test-results-<n>-of-4/` for n = 1-4, as `gh run download` writes
  them. Each must contain one `*.trx` and one `request-log/shard-<n>.jsonl`. It also reads:
  - every `tests/Integration.Tests/Builders/**/*.wire.json`;
  - `tests/Integration.Tests/Fixtures/RequestLog/noise-register.json`.
- **Join.** A test is a method (`className` plus `name` from the trx `TestMethod`) and an invocation number. It is compared
  only when every row of its method is `Passed` in both trx. A method in the slice's trx only is *new*, and one in the
  base's trx only is *different*. Otherwise it is listed as *incomplete*. A method that passed in both, with no log line in
  either, is *unlogged*. Neither *new* nor *unlogged* blocks.
- **Per test, in order**:
  1. Collapse consecutive identical `GET` and `HEAD` entries, ignoring `seq`; a repeated write keeps its count. Equal →
     **identical**.
  2. If the noise register names the test, apply its class. Equal → **register**. The classes are:
     - *order*: compared as a multiset, with role numbers stripped;
     - *poll-count*: every duplicate collapsed, not only consecutive ones, by its text with role numbers stripped; the roles
       of what remains are then renumbered by first appearance, so a reference that changes identity still shows;
     - *timestamp-name*: R2 numbers stripped;
     - *name-suffix*: a trailing 4-7 digit hex suffix compared as a value numbered by first appearance, ignoring case;
     - *if-match-value*: `If-Match` values ignored.

     An entry may name a list of classes, applied in the order name-suffix, timestamp-name, if-match-value, poll-count,
     order.
  3. If the only differences are member order outside the endpoint's `verbatim` paths (N1), or absent against `null` on
     its `absentEqualsNull` paths (N3), and the endpoint has a wire file → **allowed**, with each difference listed.
     A difference in `<octet#n>` role numbers alone is **allowed** in every test, inside register classes too: two random
     test-camera addresses in one test can share a last octet in one run and not the other.
  4. Otherwise → **different**, with a line diff of the two sequences.
- **A test that has entries in one log only** is *different*.
- **Numbers are compared by token text.** `JSON.parse` alone makes `0.5` equal to `0.50`, so the program reads the token, and
  a red test fixes the mechanism on the pinned Node.
- **Output.** A Markdown summary on stdout: both run ids, the count per outcome, and every test that is not identical, with
  at most 20 diff lines each. The full diff goes to `<out>/diff.txt`.
- **Exit code.** 1 if any test is different, or if the slice changes the comparison's own inputs. Otherwise 2 if any test
  is incomplete or any input is missing or malformed. *new* and *unlogged* do not change it.
  Otherwise 0.

**Red tests** (observed failing, quoted):
- *Docker-free, `FixtureLogic`*:
  - the scope reaches the test body;
  - a request from a task started before the test is not attributed to it;
  - a retried GET is recorded once, and a failing POST is recorded once and still attempted once;
  - `JsonContent` is not buffered;
  - each role, including a reference that changes identity, which shows as `<id#2>`;
  - no raw bearer, Basic credential, key or JWT survives in the output, nor a string under a secret-named member
    (`password`, `secret`, `clientSecret`, `client_secret`, a `token` that is not a JWT);
  - with no environment variable, nothing is installed.
- *`node --test`*: one case per outcome class and exit code, `0.5` against `0.50`, a header that a refactor added, a
  dropped request, a test present in one log only, a missing shard, and a malformed line. They run against a stub that
  reports everything as identical, so they fail on their assertions.
- *The trx sample* in `scripts/fixtures/request-log/` is trimmed from a real CI artifact.

**Characterisation of the existing suite**: S0's PR run is green with the recorder on, and `FixtureRetryPolicyTests` passes
unmodified.

**The control**:
1. Run S0's head twice: its PR run, plus a `workflow_dispatch` run of the same SHA on its branch.
   - A re-run of the same run is not used, because whether a re-run attempt replaces an artifact of the same name is
     unverified (A-P1).
2. Compare the two runs with `--runs`.
3. Each difference becomes a role or a register entry, named and backed by the two run ids. The head then changes, so two new
   runs are needed ([J8]).
4. Repeat until the comparison exits 0.

**After merging**, compare the `develop` push run of S0's merge commit against S0's last PR run. These are the two run kinds
every slice compares. Clean is prerequisite 2 (spec §0). If it is not clean, the role or register entry it needs lands as its
own supervised change before S1 is enrolled.

**Counterfactual, once, on real logs**: a scratch branch adds one header to one request in one test. Its run, compared
against S0's head run, reports exactly that test as different. The branch is then deleted.

### S1 (US1): the pin harness and cameras

- **`Builders/WireEquivalence/`**:
  - `CanonicalJson` compares two JSON texts with only N1-N3 and token-text numbers (spec §5.1), driven by a wire file;
  - `WirePin` serialises row A and row B with `JsonSerializerOptions.Web` and asserts equivalence;
  - the reader finds the wire files from the source tree, as the ten `RepositoryRoot()` helpers in the project already do
    (for example `Fixtures/AspireFixtureResourceCaptureTests.cs:138`). It does not copy them to output, so the project file
    is not edited.

  Their sample tests are red first: reordered members equal; `0.5` ≠ `0.50`; absent ≡ `null` only for a listed path; order
  inside a verbatim member kept.
- **Shard filters (J5)**:
  - S1 appends `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders.` to the shard with the fewest discovered
    tests, counted with `--list-tests`, which needs no Docker. S0 did the same for `Fixtures.RequestLog.`.
  - **Why the coverage guard still passes** (`ci.yml:588-634`): it requires the union of the four shards to equal the full
    discovered set, with no overlap.
    - The new namespace is matched by exactly one clause.
    - No existing clause can match it. Each existing clause is `<Folder>.<Class>.`, and the pin namespace is
      `Builders.<Context>`.
    - The new clause matches nothing that exists today: `grep -rn "namespace SmartSentinelEye.Integration.Tests.Builders"`
      must list only the new files.
    - Pin classes end in `PinTests`.
  - **Evidence**: the job's `OK: <n> tests, covered exactly once each across 4 shards.` line from the PR run.
  - **Deliberate break**: remove the clause on a scratch commit. The job lists the pins under "missing from the shard union".
    Then restore it.
  - `ci-shards/README.md` gains one sentence: a namespace clause is class membership for every class in the namespace.
- **Cameras**:
  - `RegisterCameraBody(Name, RtspUrl)` and `PatchCameraBody(Name?, RtspUrl?)`. Unset PATCH members are omitted
    (spec §6.6, M5).
  - `Fixtures/CameraRequests.RegisterAsync(client, body, path, ct)` returns the `HttpResponseMessage` and asserts nothing.
    18 copies assert `Created` and 6 call `EnsureSuccessStatusCode()`, so every call site keeps its own check (§5.3, J2).
  - `LayoutRequests.RegisterCameraAsync` keeps its signature and its 53 calls, and builds through the builder (FR-008).
  - Counterfactuals M1, M2, M3 and M5. M4 moves to S3, the first slice with a decimal.

### S2 (US5): the guard

- **The scanner** follows `HandlerDeconstructionScanner`: `Scan(sources)` over in-memory text, and `ReadSources()` over
  `tests/Integration.Tests/**/*.cs` minus `Builders/`, `bin/` and `obj/`.
  - It counts `new` followed by `{` (with comments and string literals stripped through `RepositorySource`, and a line break
    allowed between them).
  - It also counts `new StringContent(` with `"application/json"` in its argument list.
- **The 15 allow-list files** are each a static class with `(string RelativePath, int Count, string Reason)[] Entries`.
  `IntegrationRequestBodyTests` lists the 15 classes once, in S2, and nobody edits that list after.
- **The test fails** in four cases:
  - a count above its entry;
  - a count below its entry (lower it);
  - a file with a count but no entry;
  - an entry for a file that does not exist.
- **Reasons** come from a closed vocabulary:
  - `raw: spec 240` (and the other raw-set specs);
  - `third-party: Keycloak admin` or `MediaMTX`;
  - `non-request: <what>`;
  - `not yet migrated: S<n>`.
- **Red**: the sample-source tests run against an empty scanner and fail. They cover a body passed to `PostAsJsonAsync`, a
  brace on the next line, an anonymous object inside a comment that is not counted, a count below the list, and a missing
  entry.
- **Green**: the real-tree test at S2's base counts.

### S3 (US2): layouts, walls and the first consolidated helpers

- **Builders**: five LayoutComposition endpoints, plus overlay create and kiosk enrol (*Cross-context sites*).
- **Helpers added to `LayoutRequests.cs`**: `PublishedLayoutAsync(client, namePrefix, fab, ct)` and `CreateWallAsync`.
  Each copy's two inventories (§5.3) go in the PR body, one table per family.
  - The four `PublishedLayoutAsync` copies check identically (spec §2.3), so the helper keeps both
    `EnsureSuccessStatusCode()` calls.
  - Only the two copies in `LayoutComposition/` move here. The `Automation/` and `ServiceDefaults/` copies move in S9 and
    S10.
- **`Fixtures/IdentityRequests.EnrollKioskAsync`** is created from all 8 copies' inventories. If they differ, it returns the
  response and asserts nothing.
- **Deliberate break** of each helper that asserts: alter its check once, observe a consumer red, then revert. A helper that
  asserts nothing gets its path altered instead.
- **M4**: `0.50m` for `0.5m` in the overlay element builder turns a pin red.
- `AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs` is not edited (FR-007).

### S4-S10: the folder slices

**Each runs the same procedure** (spec §7):
1. Capture the assertion inventory and the test list on the base.
2. Commit the row-A pins for every shape that has no pin yet, and observe them green.
3. Commit the builders and row B. `git diff` on row A shows no change.
4. Commit the migration, with the inventories re-extracted and identical.
5. Lower the allow-list.
6. Show CI trx `Passed` for every migrated class.
7. Run the merge condition.

Per-slice notes:
- **S4**: `SampleLabelBody` (six copies and two near-copies) becomes the overlay builder's defaults, which equal the four
  byte-identical copies. The two parameterised copies pass their own text. `PublishWithLabelAsync` builds through the
  builder.
- **S5**: the throttle probe's bodies (`WhepAuthorizeRateLimitTests.cs:660`, `:669`) are pinned only (residual R-1).
- **S6**:
  - `Fixtures/EventRequests.IngestManualAsync` is the family helper for the five `IngestManualAsync` copies and the three
    manual `Body(kind)` copies.
  - `payload` is `verbatim` in both event wire files.
  - The MQTT lines are left to S11.
- **S7**: device registration (ten copies). `IdempotentRegistrationIntegrationTests.cs:37` keeps one key across two builder
  calls.
- **S8**: `VariableRequests.DefineAsync` becomes the family helper for `DefineAsync` and `DefineNumberAsync`, and for the
  `DefineVariableAsync` copies that CI runs (D9).
- **S9**: uses S3's, S6's, S7's and S8's helpers. `RuleFabResolutionIntegrationTests.cs:63` keeps its client and query.
- **S10**: `IdempotencyKeyReuseAcrossContextsIntegrationTests.cs` keeps the one member that differs between its two bodies.

### S11 (US4): MQTT payloads

- `PlantEventPayload(EventId, Kind, OccurredAt, Payload)` is declared in the order the copies write.
- The copies call `JsonSerializer.Serialize` with no options, which uses `JsonSerializerOptions.Default`, not `Web`. The record
  therefore names its members in wire casing, and **exact-string pins** prove it, member order included.
- `PlantFloor.Payload` builds through it.
- `MissingPayloadIsDeadLetteredIntegrationTests.cs` is not edited.
- The request log does not see MQTT, so the comparison here only shows that no HTTP request moved.

## N3: the members where absent equals `null`

These are nullable positional parameters with no default, so absent and `null` bind the same and fingerprint the same
(spec §5.1). No `RespectRequiredConstructorParameters`, `RespectNullableAnnotations` or `UnmappedMemberHandling` is set
anywhere under `src/` (grep, `0258714e`). A slice lists a member in its wire file only if one of its sites needs it.

| Endpoint | Wire paths | Source |
|---|---|---|
| `POST /layouts`, `PATCH /layouts/{id}/revisions/{n}` | `tiles[].overlayIdentifier` | `src/LayoutComposition/Api/Requests/CreateLayoutRequest.cs:26` |
| `POST /walls/{id}/switch` | `layout` | `src/LayoutComposition/Api/Requests/SwitchWallSceneRequest.cs:9` |
| `POST /overlays`, `PATCH /overlays/{id}/revisions/{n}` | `elements[].text`, `elements[].fontSizePx` | `src/OverlayDesigner/Api/Requests/ElementRequest.cs:20-21` |
| `POST /system-variables` | `initialValue`, `truthyLabel`, `falsyLabel` | `src/SystemVariables/Api/Requests/DefineVariableRequest.cs:12-14` |
| `POST /rules` | `variableName`, `valueExpression`, `overlayIdentifier`, `durationMs`, `wallIdentifier`, `sceneTarget`, `targetLayoutIdentifier` | `src/Automation/Api/Requests/CreateRuleRequest.cs:21-27` |
| `POST /events/manual` | `occurredAt` | `src/EventIngestion/Api/Requests/IngestManualEventRequest.cs:12` |
| `POST /events/webhook/{name}` | `kind`, `occurredAt` | `src/EventIngestion/Api/Requests/IngestWebhookEventRequest.cs:11-12` |
| `POST /streams/authorize` | `token`, `path`, `action`, `password` | `src/StreamDistribution/Api/StreamEndpoints.cs:472` |

**Never N3**:
- `PatchCameraRequest` (`:31`, `:34`: its `init` defaults are `string.Empty`);
- `TileRequest.RowSpan`, `ColSpan` (`CreateLayoutRequest.cs:29-30`: they default to 1);
- both `Payload` members (`JsonElement`, `IngestManualEventRequest.cs:13`, `IngestWebhookEventRequest.cs:13`), which are
  `verbatim` instead;
- `RegisterCameraRequest` (`required`, `:12`, `:14`);
- every non-nullable member.

## Tests CI never runs

Measured by a transitive call walk over the syntax scan, at `0258714e`:
- **10 tests in 8 files** carry `Measurement` or `Disruptive` and reach an own-service body.
- They reach **13 bodies built in their own files**, and 3 shared helpers.
- The other 12 files with an excluded category reach none.

| File | Tests (category) | Bodies in reach | Shared helpers in reach | Slice |
|---|---|---|---|---|
| `Automation/AcceptToDecideLatencyTests.cs` | `Accept_to_decide_p95_stays_within_the_automation_leg_budget` (M) | `:594` variable, `:624` rule | `PlantFloor.Payload` | S9, S11 |
| `Automation/FirstEventSplitTests.cs` | `Where_the_first_events_seconds_go` (M) | `:133` variable, `:149` rule; MQTT `:123` | none | S9, S11 |
| `Automation/FirstPublishPerTypeTests.cs` | `Whether_the_cost_is_paid_once_per_message_type` (M) | `:209` variable, `:222`, `:236` rules | none | S9 |
| `EventIngestion/OutboxSurvivesAKillTests.cs` | `A_revocation_committed_while_the_broker_is_down_…` (D) | `:57` webhook integration | none | S6 |
| `Fixtures/LogTailDeliversIntegrationTests.cs` | `A_restarted_resource_keeps_delivering_to_its_log_tail` (D) | `:271` webhook integration | none | S10 |
| `StreamDistribution/ProvisionedStreamSurvivesGatewayOutageTests.cs` | `A_stream_row_commits_even_when_the_gateway_is_unreachable` (D) | `:69` camera | none | S5 |
| `StreamDistribution/StreamHealthTransitionTests.cs` | `Stopping_the_RTSP_source_…`, `Restarting_the_RTSP_source_…` (D) | `:204` camera (`RegisterAsync`) | none | S5 |
| `SystemVariables/VersionSurvivesARestartTests.cs` | `The_push_path_survives_a_restart`, `The_snapshot_path_survives_a_restart` (D) | `:273` variable, `:295` layout | `RegisterCameraAsync`, `PublishWithLabelAsync`, `SetValueAsync` | S8 |

**How they are covered (D9, decided at gate 2)**:
- In any method these tests reach, a slice **only replaces a body expression**: no helper consolidated, no send moved, no
  check touched.
- The evidence is the pins, the assertion inventory, and a reviewable diff confined to the body lines. The PR names every
  test in this table that it touched.
- **The shared helpers** are covered by the CI-run callers of the same helper. `RegisterCameraAsync` alone has 53 calls in
  22 files. The CI-excluded callers receive the same code.
- **SC-003 consequence**: four private copies stay, each with a builder body. They are the `DefineVariableAsync` copies in
  `AcceptToDecideLatencyTests.cs`, `FirstEventSplitTests.cs` and `FirstPublishPerTypeTests.cs`, and the `RegisterAsync` copy
  in `StreamHealthTransitionTests.cs`.
- **Optional, never a merge condition**: a human with Docker can run these tests before and after with
  `INTEGRATION_REQUEST_LOG` set, and compare the two logs with the same program in directory mode. The Disruptive tests need
  a local stack: on the runner they fail outright (`ci.yml` comment, the "Run integration tests" step).

## Families left alone

Same-name helpers that span two or more files but are not in SC-003 (correcting spec F6, which called them all single-file):
- `CreateDraftAsync`: 6 files;
- `PostWebhookAsync`: 4;
- `ActivateRuleAsync`, `CreateAsync`, `SendAsync`, `RegisterStaticHashIntegrationAsync`, `PublishAMunichLayoutReferencingAsync`:
  3 each;
- `ActivateHighlightRuleAsync`, `CreateConditional`, `RegisterWithKeyAsync`, `RegisterAndCaptureTokenAsync`,
  `StreamsAuthorizeStatusAsync`, `AMunichOverlayBoundToAVariableAsync`: 2 each.

A shared name was not checked for shared code. Their bodies move to builders (SC-001), and their sends stay. ADR-0195's
threshold governs new code and the named families, and, like ADR-0162 §3, it does not mandate rewriting the rest.

## Phase-4a evidence, per slice

| Slice | Colour | Quoted in the PR |
|---|---|---|
| S0 | red | The `FixtureLogic` and `node --test` failures, then green. The full suite green with the recorder on. `FixtureRetryPolicyTests` unmodified. The control's final comparison (exit 0) and every role or register entry with its run ids. The counterfactual. |
| S1 | char., comparer red | The comparer's failures, then green. Row-A pins green on the base. Identical inventory and test list. M1, M2, M3, M5. The shard guard's `OK` line and its deliberate break. trx `Passed` at both ends. The comparison summary. |
| S2 | red | The sample-source failures against the empty scanner, then the real tree green. |
| S3-S11 | char. | Row-A pins green on the base. Identical inventory and test list. Each helper's §5.3 tables and deliberate break. M4 in S3. trx `Passed` at both ends. The CI-excluded tests touched. The comparison summary. |

**The assertion inventory** is `specs/534-every-request-body-written-once/assertions.sh`, created in S1. It is 227's extractor
with two more statement kinds, `EnsureSuccessStatusCode()` and `Assert.`, matched like `.Should`. 227's own script is not
edited, and the extension is stated in S1's PR.

## Residuals

- **R-1, clients the recorder cannot reach** (spec §5.5):
  - Keycloak clients, the gateway rate-limit client, the in-process hosts, RabbitMQ management, SignalR connections and MQTT;
  - the throttle probe, which carries two own-service bodies (`WhepAuthorizeRateLimitTests.cs:660`, `:669`). Pins cover
    those.
- **R-2, tests CI never runs**: 10 tests and 13 bodies, covered as above.
- **R-3, a literal inside a role** is invisible to the log. Pins and FR-003's textual rule cover it.
- **R-4, a server-side rename of an optional member** is still silent at run time (spec Q1's accepted consequence).
- **R-5, requests outside any test** (constructors, `InitializeAsync`, `DisposeAsync`, the fixture) are counted, not compared.
  None sends an own-service body today: 6 lifecycle methods send `GET` warm-ups and bodiless teardown calls, and the
  fixture's 696 unscoped requests in run 50531103189 are not inspected.
- **R-6, the guard cannot tell a justified raise** from an unjustified one. Review judges that.
- **R-7, the comparison runs outside CI.** A human who merges a slice by hand must run it too, and ADR-0195 says so.
- **R-8, theory rows are told apart by invocation order** (`Before(MethodInfo)` carries no row). That is deterministic,
  because the rows run in data order within a shard.
- **R-9, four private copies stay** (gate 2, Q3), each with a builder body and its own send and check:
  - the `DefineVariableAsync` copies in `Automation/AcceptToDecideLatencyTests.cs`, `FirstEventSplitTests.cs` and
    `FirstPublishPerTypeTests.cs`;
  - the `RegisterAsync` copy in `StreamDistribution/StreamHealthTransitionTests.cs`.

  Only CI-excluded tests reach them, so the request log cannot show that a consolidation kept them unchanged.

## Risks

- **R1, the scope may not reach the test body** (spec A5). The first red test decides. The fallback is a static scope. It is
  sound because the Aspire collection runs one test at a time, but it would also attribute background requests made during
  a test, and the control would show them as noise.
- **R2, noise the first control misses.** A later slice would block on it. The cost is a supervised register entry and a
  re-run, not an unsafe merge.
- **R3, rebase churn.** Each merge restarts every parked comparison, and batch A fills the cap of three.
- **R4, unrelated features adding bodies** during the run must raise their file's entry or use a builder. A raise in a folder
  that is already migrated is a review finding (spec US5).
- **R5, ADR-0194's selection could someday run fewer than four shards** for a test-only PR. The comparison then exits 2
  instead of passing on a partial log.
- **R6, recorder cost on the request path**: one `SerializeToUtf8Bytes` per JSON body. S0's phase 5 measures it locally and
  quotes it. The CI-run timing tests (`CameraCatalog/CommandLatencyTests.cs` and the others in spec §6.5) must stay green
  with the recorder on.
- **[ASSUMPTION A-P1]** Whether a re-run attempt can upload an artifact of the same name is unverified. The control uses a
  separate dispatch run. For a flaked slice the normal red path applies before any comparison.

## Gate 2 decisions (2026-12-19)

The owner approved this plan as written, accepted ADR-0195, and answered the three questions with the recommendation:

| # | Question | Answer |
|---|---|---|
| Q1 | Where does the lane's brief learn the merge rule? | In this branch: one paragraph in `.claude/commands/next-issue.md` §7, a pointer from `deliver-board.md`, and the `merge:request-log` label, created by the orchestrator before S1 is enrolled. |
| Q2 | Does S0 run supervised? | Yes. Its issue never carries `agent:ready`. S1-S11 are lane slices. S0 decides what every later comparison cannot see (its roles and noise register), its control loop needs judgement, and it edits `ci.yml`. |
| Q3 | In the reach of a test CI never runs, may a slice consolidate a helper on static proof alone? | No. Only the body expression changes (D9). The four private copies stay and are residual R-9. SC-003 lists them. |

## Spec changes made with this plan

- Status and lane lines, the ADR number, and §0 items 2 and 3: the post-merge control, and the lane runs the comparison.
- §5.5: Node chosen; the log path beside the trx; flushed per test.
- §8 rule 0: a missing role blocks the slice and is added supervised, never in the PR it would clear.
- FR-011: two namespace clauses. FR-014: the decided merge rule. §12: Q5.
- F6: the 13 multi-file families. J9: updated.
- After gate 2: SC-003 lists the four copies Q3 keeps, SC-006 names the lane-brief files, §0 says US0 runs supervised, and the
  status line records the gate.
