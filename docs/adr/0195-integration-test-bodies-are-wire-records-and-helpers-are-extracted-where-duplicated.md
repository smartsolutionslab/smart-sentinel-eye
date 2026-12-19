# ADR-0195: Integration-Test Bodies Are Test-Local Wire Records, and Helpers Are Extracted Only Where Duplicated

**Status:** **Accepted** (owner, 2026-12-19, at spec 534's Plan gate)
**Date:** 2026-12-19
**Supersedes:** —
**Superseded by:** —
**Amends:** ADR-0144, the merge condition, only for PRs that move
integration-test request bodies (§7)
**Relates to:** ADR-0054 (hand-written fluent builders; applied, not
restated), ADR-0162 (the e2e counterpart), ADR-0103 (the Aspire fixture),
ADR-0109 (contention files), ADR-0139 / constitution §Testing (refactors stay
green), ADR-0194 (the `verdict`), ADR-0036 (smallest change)
**Specified by:** `specs/534-every-request-body-written-once/spec.md`

## Context

`tests/Integration.Tests` holds 287 files. Spec 534 measured how they send
request bodies (§1-2), and five findings bound this decision:

- **Every body is retyped.** 359 anonymous objects and 11 hand-written JSON
  strings go to our own services, across all 24 body-bearing endpoints.
  `{name, rtspUrl}` is written 44 times, and the single-tile layout 28 times.
  A text label is a private method in six files.
- **A misspelled optional member compiles and is ignored.** No service sets
  `UnmappedMemberHandling`. `AnonymousIngestIsRefusedTests.cs:55` has sent a
  `source` member, which the request record never declared, for the life of
  the file.
- **The services' request DTOs are out of reach on purpose.** The test
  project references no `Api` project. The DTOs deconstruct into domain value
  objects (ADR-0069). Specs 240 and 264 require anonymous objects where a test
  must omit a member. Copying a sibling's body was each PR's smallest change,
  and spec 240's plan and `PlantFloor.cs:20-25` record that as deliberate.
- **The copies do not check the same thing.** Of 25 private
  camera-registration copies, 18 assert `201 Created`, 6 accept any 2xx, and
  one asserts nothing. One helper would loosen 18 checks or tighten 7.
- **The tests are the code under change**, so "covering tests pass
  unmodified" cannot hold literally. ADR-0162 §6 met this for e2e. Here a
  refactor can also change *what the stack receives* while every assertion
  passes, and spec 534's gate 1 asked for that to be shown on the stack.

ADR-0054 already decides that request bodies get hand-written fluent
builders with defaults under the test project's `Builders/`. Nothing decides
what they build in Integration.Tests, where a setup helper lives, when one is
extracted, what it may assert, or how such a move is proved.

## Decision

**1. What a body is.** In `tests/Integration.Tests`, a request body to one of
our services is a **test-local wire record**: an `internal sealed record` per
body-bearing endpoint (plus the records nested in it), with members named as
on the wire and serialised with the defaults `PostAsJsonAsync` uses. A record
is **complete** when created: every member of the server's request record.
The services' `Api/Requests` types are not referenced, and nothing moves into
`Shared.Contracts`. The builder ADR-0054 asks for builds this record and is
**pure**: no I/O, clock, client, token or fab; no validation, clamping,
rounding or normalisation; a random value only where every site it replaces
generated one, with the same expression.

**2. Location.** Wire records, their builders and their wire rules (§6) live
in `Builders/<Context>/`, where `<Context>` is the bounded context that maps
the endpoint. Shared multi-step setup lives in `Fixtures/<Context>Requests.cs`,
one static class per context. The existing four (`Layout`, `Overlay`, `Rule`,
`Variable`) are extended, not replaced, and their public signatures stay.
Folder-local helpers that already exist stay where they are.

**3. Extraction threshold.** Bodies have none: every body to our services is
built through its record, because the type is the point. A multi-step setup
moves to `Fixtures/` when it has **a second caller in a different file**
(ADR-0162 §3). Repetition inside one file is that file's business. This ADR
does not mandate rewriting duplicates beyond the families a spec names.

**4. What a helper may assert.** Only what **every** copy it replaces
asserted. A copy is replaced only when its request sequence (method, path,
query, precondition and idempotency headers, principal) and its check
inventory both equal the helper's. Otherwise the shared code stops at the
body, or returns the response, and the call site keeps its own check. A
helper never picks a fab, version, key or principal its copies did not. A
copy's variant is a parameter, never silently unified away.

**5. Bodies that are wrong on purpose stay raw.** A file whose subject is a
body's *shape* (a missing member, an explicit `null`, an unknown member) is
not migrated. It is held whole, and the guard's allow-list (§8) carries it
with the spec that made it. A body whose *values* are invalid but whose shape
is valid is migrated, which is why builders validate nothing.

**6. How a move is characterised.** A move into `Builders/` or `Fixtures/` is
behaviour-preserving (ADR-0144 §4a). The evidence is:

- a **wire-equivalence pin** per (endpoint, shape). Row A is the original
  anonymous object, copied verbatim from a cited line and observed green
  before the builder exists. Row B is the builder. Equivalence allows three
  normalisations, each following from how the server binds: member order
  outside `JsonElement` members; string escaping and charset; absent against
  `null` for members listed in the endpoint's wire-rules file. Numbers compare
  by token text, because the idempotency fingerprint keeps a decimal's scale;
- the **assertion inventory** of every touched file, byte-identical (specs 137
  and 227), and the discovered test list, identical apart from new tests;
- every migrated class `Passed` in the CI trx at both ends;
- for each consolidated helper, the two inventories of §4 and **one deliberate
  break**: its check or path is altered once, a consumer is observed red, and
  the change is reverted;
- a **request-log comparison** (§7).

**7. The merge condition.** A PR that moves request bodies in
Integration.Tests merges only when its `verdict` is green (ADR-0194) **and**
the comparison of its request log against its parent's full run on `develop`
is **clean**: no test *different*, and every test compared. The fixture's
clients record each request a test makes, with run-random values replaced by
numbered roles. A committed program compares the two runs per test and
reports *identical*, *allowed* (only the normalisations of §6), *register* (a
variation named in a committed noise register) or *different*.

In the autonomous lane the orchestrator runs the comparison once the
`verdict` is green. Clean merges. *Different* blocks the issue with
`agent:blocked` and the comparison's output, and gets no retry. A comparison
that could not run because an input is missing is completed once and run
again, then blocked. A human who merges such a PR by hand runs the same
program. A normalisation role or noise-register entry is added only with two
runs of one commit that show the variation, and never in the PR it would
clear.

**8. The guard.** `tests/Architecture.Tests` counts anonymous object
creations and hand-written `application/json` string bodies per file under
`tests/Integration.Tests`, outside `Builders/`. It checks them against
**exact** allow-list entries, one list file per test folder, each entry with a
reason. A count above its entry fails, and so does a count below it, which
asks for the entry to be lowered so the list cannot go stale. The end state
is non-zero only for the raw set (§5), third-party bodies, and anonymous
objects that are not request bodies.

## Consequences

**Positive**

- A wire member name is written once, and a misspelling on the test side no
  longer compiles. The `source` defect cannot recur in a migrated file.
- An Integration.Tests refactor is characterised at two levels: literal
  values, from the pins, and what the stack received, from the comparison.
  Before this ADR it had neither.
- The ratchet holds the end state while other features keep adding tests.
- Write-once records and per-context helper files keep parallel branches
  disjoint (ADR-0109).

**Negative / costs**

- **A server-side rename is still caught only at run time**: loudly for a
  required member, silently for an optional one. The records are an
  independent, third declaration of the wire shape, as the TypeScript clients
  are a second.
- **A slice costs two CI runs and a comparison**, and every merge restarts the
  comparison of every parked branch.
- **These PRs are no longer merged by CI alone.** The comparison runs outside
  CI, and a human merging by hand must remember it.
- **The recorder sees only the fixture's clients**, not Keycloak, the throttle
  probe, SignalR, MQTT or the tests CI never runs (`Measurement`,
  `Disruptive`, `Maintenance`). For those, pins and the inventory are the only
  evidence.
- **The guard cannot tell a justified raise from an unjustified one.** Review
  decides.

## Alternatives Considered

### Reuse the services' `Api/Requests` DTOs

Rejected (spec 534 Q1). It needs an `Api` project reference per context. The
DTOs deconstruct into domain value objects, coupling the test project to every
Domain. They cannot express the malformed shapes specs 240 and 264 test, and
`EditDraftRequest` exists in two namespaces.

### Move the request DTOs into `Shared.Contracts`

Rejected. It changes `src/` for a test concern and adds versioning obligations
to records no second .NET caller uses.

### Keep anonymous objects and add a schema check

Rejected. A misspelling would still compile, and the check would need a
published OpenAPI document per context, which the services do not publish.

### Snapshot or approval testing

Rejected. It needs a new package, and a snapshot records a shape without
typing it.

### A Roslyn analyzer as the guard

Rejected. It needs a new package and an analyzer project. A text scanner with
sample-source tests is enough, as `HandlerDeconstructionScanner` shows.

### Pins only, without a request log

Rejected at spec 534's gate 1. A pin compares a body. It cannot see a request
that a refactor added, dropped, reordered or redirected, a header that moved,
or a principal that changed.

### The comparison as a CI job

Rejected. It would need another run's artifacts, `actions: read` and base-run
discovery inside `ci.yml`, and it would run on every PR rather than these.

### Leave it

Rejected. The copying is recorded as deliberate and deferred
(`PlantFloor.cs:20-25`, spec 240's plan). While it waited, `PlantFloor`'s
payload came to be hand-serialised in twelve more places.

## Implementation Notes

- Spec 534 carries this ADR in 12 slices (its plan, *Slices*). The recorder
  lands in `tests/Integration.Tests/Fixtures/RequestLog/`, the comparison
  program in `scripts/request-log-compare.mjs` with a `node --test` guard in
  the existing `test:guards` glob, and the guard in `tests/Architecture.Tests`.
- **Landed with the acceptance**: ADR-0144's "Amended by: ADR-0195" line, and
  one paragraph in `.claude/commands/next-issue.md` §7 (an issue labelled
  `merge:request-log` merges only when the comparison is clean, and is handled
  as in §7 otherwise), with a pointer to it from `deliver-board.md`. The label
  is created before the first such slice is enrolled. Spec 534's US0 slice,
  which builds the recorder and the program, runs in the supervised lane.
- ADR-0054 is not edited. This ADR applies it to Integration.Tests and restates
  none of it.
