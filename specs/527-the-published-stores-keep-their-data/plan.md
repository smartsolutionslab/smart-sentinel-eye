# Implementation Plan: The published stores keep their data

**Branch**: `fix/3328-publish-composition` | **Date**: 2026-12-14 | **Spec**: [spec.md](./spec.md) | **Issue**: #3328

**Status**: Q1 answered 2026-12-17: **K-A**. US1 and US2 are built. *Before the answer:* blocked on spec Q1. **US1 is buildable under K-A and K-C**, and this plan specifies it. **US2 applies only if Q1 = K-A.**
§If Q1 = K-B, at the end, sketches what K-B would change.

## Summary

Publish mode composes `postgres` and `rabbitmq` with no data volume. Their volume calls sit in `DeveloperLanePersistence`, which runs only
when `isPersistentDevStack` holds, and that flag is false whenever `isRunMode` is false (`StackLanes.cs:29`). The fix adds a separate
publish-lane call: `WithDataVolume()` when `!isRunMode`. The developer-lane methods stay exactly as they are, because the Developer snapshot
pins their annotation order (lifetime, then volume, then pgAdmin). Under K-A, one trap comment at the Keycloak declaration records the half
that waits for #1015.

## Technical Context

- **Project**: `src/AppHost` only (composition root, ADR-0024). No bounded context, domain model, message, contract or migration.
  **Boundary rules**: not engaged. The AppHost references context projects only as Aspire project resources.
- **Stack**: Aspire 13.6.5 (`Aspire.AppHost.Sdk/13.6.5`). The postgres and RabbitMQ `WithDataVolume` extensions are
  `Aspire.Hosting.PostgreSQL` 13.6.5 and `Aspire.Hosting.RabbitMQ` 13.6.5.
  - `WithDataVolume()` on postgres targets `/var/lib/postgresql/data`, on RabbitMQ `/var/lib/rabbitmq`. The spike observed both.
  - RabbitMQ's `RunWithStableNodeName` adds nothing in publish mode. The spike's manifest has no `RABBITMQ_NODENAME`.
- **Tests**: `tests/Integration.Tests`, category `FixtureLogic`. These compose with `DistributedApplicationTestingBuilder.CreateAsync`,
  which starts nothing and needs no Docker (ADR-0103). xUnit + Shouldly, sentence-style names (ADR-0052, ADR-0053).
- **Latency (§IV)**: no leg. **Performance, scale**: n/a.

## Constitution Check

| Principle | Status |
|---|---|
| §VI Aspire is the composition root | **Holds, and is the reason for the fix.** The resource is declared in the AppHost through the Aspire integration's own `WithDataVolume`, with no out-of-band config. |
| §I On-prem, no cloud dependency | Unchanged by this slice. F1 records that publish already breaks it for `storage`. |
| §II, §III (value objects, boundaries) | Not engaged: no domain code. |
| §IV Latency | No leg. |
| §Data Retention, §Availability | The slice is what lets them survive a container restart in a published deployment. |
| §Testing: red first, characterisation unmodified | Phase 4a below. |
| Lane limits (ADR-0144) | No ADR, no constitution change, no deployment value. Keycloak (Q1) is left to the owner. |

## Design

### 1. `src/AppHost/PublishLanePersistence.cs` (new)

The new class mirrors `DeveloperLanePersistence` and `RunLaneOverrides`: one extension per resource, taking the lane flag, so a call site
reads the same in every lane.

```csharp
internal static class PublishLanePersistence
{
    internal static void WithPostgresPublishLaneDataVolume(this IResourceBuilder<PostgresServerResource> postgres, bool isRunMode);
    internal static void WithRabbitMqPublishLaneDataVolume(this IResourceBuilder<RabbitMQServerResource> rabbitmq, bool isRunMode);
}
```

- Each method calls the integration's own `WithDataVolume()`, with no name and no target, when `!isRunMode`, and does nothing otherwise.
- The gate is `!isRunMode` alone. That is the same reading `AppHost.cs:246`, `:549` and `:578` use for "absent from publish mode".
  `PersistentStack`, `E2ETests` and `ScenarioSimulator` are run-lane switches and are not consulted.
- The header comment is at most two lines of *why*: publish mode is what a deployment runs, so the stores keep their data there, and the
  persistent lifetime and pgAdmin stay developer-only.
- Use `var` and no underscores. Guards are not needed, because the receivers are the builder's own.

**Rejected: widening `DeveloperLanePersistence`'s gate to `isPersistentDevStack || !isRunMode` for the volume only.** It would mean
splitting each method's single fluent chain into two conditionals, and reordering volume ahead of lifetime moves the Developer snapshot's
annotation indices (`Developer.snapshot.txt:40-42`, `:92-94`). That is a characterisation failure, and so a block. The class header also
says *"developer lane only"*, which would become false.

### 2. `src/AppHost/AppHost.cs`: two call lines

- `postgres.WithPostgresPublishLaneDataVolume(isRunMode);` goes directly after `:111` (`postgres.WithPostgresDeveloperLanePersistence(…)`).
- `rabbitmq.WithRabbitMqPublishLaneDataVolume(isRunMode);` goes directly after `:128` (`rabbitmq.WithRabbitMqDeveloperLanePersistence(…)`),
  before `WithDeadLetterAgeOutPolicy`.

In publish mode this appends one `ContainerMountAnnotation` after each resource's last existing annotation (postgres `[8]`, rabbitmq
`[6]`). In run mode it adds nothing.

### 3. (K-A only) `src/AppHost/AppHost.cs`: a trap comment

Add one two-line comment paragraph directly above the `// A persistent keycloak keeps its data volume…` comment (`:162`):

> Publish mode runs Keycloak's production `start` with no database, hostname or HTTP/TLS settings and no volume, and Keycloak refuses to
> boot without the hostname and the HTTP/TLS settings.

Wording may be tightened, but it must keep the two facts. It must carry no issue or spec number (FR-008); the hand-off to #1015 lives on
the issue, not in source.

### Files

```text
src/AppHost/PublishLanePersistence.cs                                   new, about 25 lines
src/AppHost/AppHost.cs                                                  +2 call lines (US1); +2 comment lines (US2, K-A)
tests/Integration.Tests/AppHostStackPersistenceTests.cs                 R1 (theory, 2 cases) and R2 added; existing members untouched
tests/Integration.Tests/AppHostComposition/Publish.snapshot.txt         two lines inserted (declared edit)
```

**Not touched**: `DeveloperLanePersistence.cs`, `StackLanes.cs`, `RunLaneOverrides.cs`, the other four snapshots,
`AppHostCompositionCharacterisationTests.cs`, every shard filter (both classes are already registered: shard 3 and shard 4), `deploy/**`,
`docs/adr/**`, the constitution.

## Phase 4a: which colour (ADR-0139, ADR-0144)

**US1 is behaviour-changing, so it starts red.** The publish composition gains two mounts.

**US2 (K-A) is behaviour-preserving, so it is characterisation.** A comment cannot move the model. All five snapshot lanes prove it,
unmodified.

### Red tests (must be observed failing by assertion on the unfixed tree, output quoted verbatim in the PR)

**R1**: a new theory in `AppHostStackPersistenceTests`, `A_published_store_mounts_a_data_volume_at_its_data_directory(string resource,
string target)`, with two cases: `("postgres", "/var/lib/postgresql/data")` and `("rabbitmq", "/var/lib/rabbitmq")`.
- It composes `PublishArguments`, a new private static array: `[.. DevArguments, "--operation", "publish", "--publisher", "manifest",
  "--output-path", "pub.json"]`. That is the same publish argument set as the snapshot test's lane. It is copied, not shared, following
  the class's ADR-0109 precedent recorded in its doc comment.
- It collects the `Target` of every `ContainerMountAnnotation` of `Type == Volume` on that resource, and asserts the list contains
  `target`. The message names the lane, the resource and the observed targets.
- **Predicted red, both cases**: the list is empty (`… should contain "/var/lib/postgresql/data" but was actually []`, and the same for
  `/var/lib/rabbitmq`). Neither resource carries any `ContainerMountAnnotation` in publish today (`Publish.snapshot.txt:25-39`, `:67-75`).

**S1**: the Publish snapshot, as a declared edit. Hand-edit `tests/Integration.Tests/AppHostComposition/Publish.snapshot.txt` *before* any
production change. Insert exactly these two lines and nothing else.
- After line 39 (`      arg[1] "max_connections=500"`):
  ```text
    [8] ContainerMountAnnotation { IsReadOnly=False, Source="smartsentineleye.apphost-<hash>-postgres-data", Target="/var/lib/postgresql/data", Type=Volume }
  ```
- After the original line 75 (rabbitmq's `[5] EndpointAnnotation … Name="management" …`):
  ```text
    [6] ContainerMountAnnotation { IsReadOnly=False, Source="smartsentineleye.apphost-<hash>-rabbitmq-data", Target="/var/lib/rabbitmq", Type=Volume }
  ```
- These are `Developer.snapshot.txt:42` and `:94`, character for character, with the index renumbered. The test normalises the hash to
  `<hash>` (`AppHostCompositionCharacterisationTests.cs:231-236`). The spike's manifest confirmed that the volume is the only addition,
  with no `RABBITMQ_NODENAME` callback.
- **Predicted red**: `lane 'Publish', resource 'resource postgres : PostgresServerResource': … differs … at line 40`, where the snapshot
  has the `[8] ContainerMountAnnotation` line and the composed model has `resource camera-catalog-db : PostgresDatabaseResource`. The
  totals are snapshot 1016 lines and composed 1014.

**How snapshots are updated here, and why this counts as a declared edit.** The snapshot class has **no regeneration path on purpose**
(`AppHostCompositionCharacterisationTests.cs:31-37`). Its failure text, *"revert the production change rather than editing the snapshot"*,
is the refactor guard from spec 354, and a refactor must leave it alone. A behaviour change edits the snapshot **by hand, first**, and
observes it red against the unedited AppHost. Spec 495 plan item 7 and commits `b91b308c` and `c9be943f` did this (*"Declared consequence
of … Hand-edited"*). So:
- the edit lands in the red commit, written by the test-writer;
- the engineer may not touch it;
- the PR quotes the red output and says the composition moved on purpose;
- only the `Publish` lane's file changes.

If the green run shows **any** difference beyond these two lines, the prediction was wrong, or the change moved more than FR-005 allows.
**Stop and report; do not re-edit.**

### Guards (green before and after, unmodified, or added green)

**R2** (new, a guard): `The_publish_lane_pins_no_container_lifetime_and_composes_no_pgadmin`. Over `PublishArguments`,
`PersistentResourceNames(resources)` is empty and the names exclude `pgadmin`. It is green today and must stay green (FR-003). It earns
its place through counterfactual M4.

**Characterisation, captured green first and green after, unmodified**:
- `AppHostCompositionCharacterisationTests`: the `Developer`, `EndToEndJob`, `IntegrationFixture` and `Unparseable` lanes (FR-004). The
  `Publish` lane is S1.
- `AppHostStackPersistenceTests`: all eight existing members, including `The_e2e_lane_mounts_no_data_volume` and
  `The_integration_fixture_composes_no_persistent_container_and_no_volume`.
- `AppHostE2ESwitchTests` and `AppHostReplicaCountTests`, which compose run mode and must not notice.

A characterisation assertion that has to change is a **block**, not an edit.

### Counterfactuals (orchestrator, phase 5; each on a scratch copy of the green tree, reverted after)

| ID | Mutant | Expected red | Expected green |
|---|---|---|---|
| M1 | delete the postgres publish call | R1 `postgres`; S1 at line 40 | R1 `rabbitmq`, R2, the four run lanes |
| M2 | delete the rabbitmq publish call | R1 `rabbitmq`; S1 at the rabbitmq insert (line 77) | R1 `postgres`, R2, run lanes |
| M3 | postgres: `WithVolume("probe", "/var/lib/postgresql")` in place of `WithDataVolume()` | R1 `postgres` (target `/var/lib/postgresql`); S1 at line 40 | R1 `rabbitmq`, R2 |
| M4 | dev leak: call `WithPostgresDeveloperLanePersistence(isPersistentDevStack \|\| !isRunMode)` | R2 (postgres persistent, `pgadmin` present); S1 | the four run lanes |
| M5 | every lane: drop the `!isRunMode` condition in both methods | `The_e2e_lane_mounts_no_data_volume`, `The_integration_fixture_composes_no_persistent_container_and_no_volume`, the `EndToEndJob` and `IntegrationFixture` lanes; `Developer`/`Unparseable` red or throwing (a second mount at the same target) | — |

M5 is the proof that the run lanes are guarded by tests that already exist, not by this spec's new ones.

## Phase 5: verification procedure (orchestrator; the note goes on the PR and in `verification.md`)

Use the SDK matching `global.json` (10.0.4xx). On this machine that is `~/.dotnet` (`DOTNET_ROOT=$HOME/.dotnet`).
`/usr/local/share/dotnet` lacks it.

1. **The emitted artefact.** Run on `origin/develop` and on the branch tip, each from its own worktree:
   `dotnet run --project src/AppHost -- --operation publish --publisher manifest --output-path <scratch>/<side>/manifest.json`.
   Diff the two `resources` maps.
   - **Expected**: exactly `postgres.volumes` and `rabbitmq.volumes` added, one entry each, at the FR-001 and FR-002 targets. No other
     key on any resource changes.
   - This is the spike's result, re-observed on the real change.
2. **The targets are where the pinned images keep their data.**
   - `docker run --rm --entrypoint printenv timescale/timescaledb:2.27.1-pg17 PGDATA` should print `/var/lib/postgresql/data`.
   - `docker run --rm --entrypoint sh rabbitmq:4-management-alpine -c 'echo $HOME'` should print `/var/lib/rabbitmq`.
3. **The declared volume keeps the data.** Use throwaway containers and volumes named `v527-*`, removed afterwards; never touch a
   developer's `smartsentineleye.apphost-*` volumes.
   - **Postgres**: run with `-v v527-pg:/var/lib/postgresql/data`. Create a table and a row. Then `docker rm -f` and run again on the same
     volume: the row is present.
   - **RabbitMQ**: run with `-v v527-rmq:/var/lib/rabbitmq`. Declare a durable queue and publish one persistent message. Then:
     - `docker restart`: the message is present;
     - `docker rm -f`, then run again on the same volume **without** `--hostname`: the queue is absent;
     - repeat with a fixed `--hostname`: present.

   The last two record the Edge Case. They are observed, not fixed.
4. **Tests.** Run `AppHostCompositionCharacterisationTests` and `AppHostStackPersistenceTests` in Release. Quote the pass counts.
5. **Latency**: not on the SLO path. Say so in the note.

## Risks

- **The snapshot prediction is off by a character.** The test-writer copies the two lines from the Developer snapshot rather than retyping
  them. If the green run still differs, stop (Phase 4a).
- **The test-writer may render the snapshot** from a scratch application of §1-§2 to confirm the two lines, as `b91b308c` did. That
  scratch edit must be reverted before the red commit; the committed red tree has no production change.
- **The volume name's hash** (spec Edge Cases, corrected at phase 6). In publish it hashes the AppHost project name, so it is stable across machines. It changes only if the project is renamed or Aspire changes the publish hash. It is visible in the phase-5 manifest; #1015 inherits those two risks.
- **The RabbitMQ node name** (spec Edge Cases, [ASSUMPTION]). Phase 5 step 3 shows it; #1015 inherits it.

## §If Q1 = K-B (sketch only; to be planned properly once the owner picks scope and mechanism)

- **Composition-time throw.** In `!isRunMode`, throw with a message naming the missing Keycloak settings and that the deploy layer must
  supply them.
  - The `Publish` lane of `AppHostCompositionCharacterisationTests` and `Publish.snapshot.txt` are replaced by a red test asserting
    `CreateAsync` with publish arguments throws that message. This is a **declared replacement of a characterisation lane, which only
    the owner can approve.**
  - R1, R2 and phase 5 step 1 become unobservable. US1's code stays, inert until the refusal is lifted.
- **Publish-time refusal.** Use a pipeline step required by publish (an experimental Aspire API; local pragma, owner to accept). Composition
  is unchanged, so S1, R1 and R2 stand.
  - Red: an integration test that runs the publish operation in-process, or `dotnet run -- --operation publish` as a subprocess, and
    asserts a non-zero exit and the message.
  - Phase 5 shows the refusal for both the manifest route and `aspire publish`. Phase 4 must first establish that the API exists and
    behaves as described on 13.6.5.
