# Feature Specification: The published stores keep their data

**Feature Branch**: `fix/3328-publish-composition`

**Created**: 2026-12-14

**Status**: Q1 answered by the owner on 2026-12-17: **K-A, defer Keycloak to #1015**. Phase 4 resumes. The rest of this status paragraph records the gate as it stood.

*Before the answer:* **BLOCKED at the phase-1 gate on Q1** (Keycloak in the publish composition). US1 (postgres and rabbitmq volumes) needs no
decision and is specified in full. US2 is drafted for the recommended answer, **K-A**. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3328. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "AppHost Publish composition: postgres and rabbitmq have no volume, and Keycloak runs `start` with no database, hostname or
HTTP settings" (#3328, found in the whole-system review of `develop` at `397f8ad2`, read-only).

**Governing decisions**:
- **Constitution §VI** (`constitution.md:299-303`): the production path is `aspire publish --target k8s` generating Helm charts for k3s,
  and *"it has never been run"*. **ADR-0000 rows 024 and 025** (row 025 amended by ADR-0159) say the same: the AppHost composition is
  meant to be the source of the production charts. **ADR-0130** and issue #1015 carry the unbuilt publisher.
- **Constitution §Data Retention** (audit 365 d, events 90 d and variable history 180 d, all hot in Postgres) and **§Availability**
  (24/7). Neither can hold through a database that empties when its container restarts.
- **ADR-0153** (one instance per service; no deployment artefact exists). **ADR-0159** (one realm per deployment).
- **ADR-0106** (the gateway is the TLS edge) and **ADR-0192**, which keep Keycloak *off* the gateway: *"Keycloak, the SignalR hub and
  WebRTC media stay direct"* (`docs/deployment-frontend-env.md:48`). So no decision covers Keycloak's TLS.
- **ADR-0125**: the Postgres connection budget (500 = 378 service ceiling + 100 reserve) counts nine services and no Keycloak.
- **ADR-0155**: Azurite, and its claim about publish mode (finding F1).
- **Spec 333** (the `PersistentStack` switch and the lanes). **Spec 354** (the composition snapshots, including the Publish lane).
  **Spec 495** (the precedent for a declared snapshot edit).
- **Owner rulings on #2878**: on 2026-10-20 the production realm was assigned to a deploy-time overlay, and *"ADR deferred to #1015"*. On
  2026-10-27: *"no guard split out now. Stays waiting on #1015"*. **Spec 440**, follow-up 9: refusing one dev default in publish mode
  is *"a new, partial policy"*.
- ADR-0139 and ADR-0144 (red first; two colours; the lane), ADR-0037 (phases), ADR-0036 (smallest change), ADR-0052, ADR-0053 and
  ADR-0103 (test conventions; the Aspire testing builder).

**No new ADR is needed for US1 or US2.** Option K-C would need one (Q1).

**Latency budget (§IV): no leg.** The change is confined to the publish-mode composition. No run-mode resource changes, and nothing on
the event-to-overlay path changes.

## The issue's claims, checked (2026-12-14, `origin/develop` at `63000828`)

| # | Claim | Verdict | Evidence |
|---|---|---|---|
| 1 | `postgres` carries no volume in Publish; Developer mounts `postgres-data` | **True** | `Publish.snapshot.txt:25-39` has no `ContainerMountAnnotation`. `Developer.snapshot.txt:42` has `postgres-data`. The manifest emitted by `--operation publish --publisher manifest` (Aspire 13.6.5, run 2026-12-14) has no `volumes` on `postgres`. Cause: `StackLanes.cs:29` (`isPersistentDevStack = isRunMode && …`), which gates `DeveloperLanePersistence.cs:16-27`, called at `AppHost.cs:111`. |
| 2 | `rabbitmq` likewise | **True** | `Publish.snapshot.txt:67-75`, `Developer.snapshot.txt:94`, and the same manifest. Gated the same way at `DeveloperLanePersistence.cs:29-39`, called at `AppHost.cs:128`. |
| 3 | `keycloak` runs `start` with only admin, health and feature variables | **True** | `Publish.snapshot.txt:85-88` (the four `KC_*` variables), `:92` (`start`) and `:94` (`--import-realm`). Developer runs `start-dev` (`Developer.snapshot.txt:124`). `Aspire.Hosting.Keycloak` switches the command by execution mode; `AppHost.cs:146-151` names neither command. The manifest has `args: ["start", "--import-realm"]` and those four env keys. `KC_DB` and `KC_HOSTNAME` appear nowhere in `src/`. |
| 4 | Production mode refuses to boot without a hostname and HTTPS keys or `http-enabled` (*"documented, not observed"*) | **True, now observed** | Two throwaway runs of `quay.io/keycloak/keycloak:26.6.4` (the pin), with exactly the publish env, were removed afterwards. (a) `start`: *"Key material not provided to setup HTTPS. Please configure your keys/certificates, or if HTTPS access is not needed see the `http-enabled` option."* (b) The same plus `KC_HTTP_ENABLED=true`: *"ERROR: hostname is not configured; either configure hostname, or set hostname-strict to false"*, exit 1. |
| 5 | If it booted, its H2 store would sit in the container and runtime-created clients would vanish on restart | **True in premise, moot in fact** | Both runs warned: *"Usage of the default value for the db option in the production profile is deprecated. Please explicitly set the db instead."* Publish gives Keycloak no volume either (Developer has `keycloak-data`, `Developer.snapshot.txt:130`). It never gets that far (claim 4). |
| 6 | "Separate from the known *publisher never run* gap" | **True** | The composition emits these defects whatever publisher reads it. Nothing reads it yet (below). |

## What consumes the Publish composition today

**Nothing deploys it.**
- No CI job publishes: `.github/workflows/ci.yml` contains no `publish` step.
- No chart is generated or consumed. `deploy/` holds the Mosquitto README and a values sketch, nothing else, and the AppHost references no
  `Aspire.Hosting.Kubernetes` package (`SmartSentinelEye.AppHost.csproj`).
- No document tells anyone to run it. Constitution §VI records it as never run.

**Its only consumer is a test.** `AppHostCompositionCharacterisationTests` has a `Publish` lane (`:73`, `:113-122`). It composes in memory
and writes nothing (spec 354). People have also run it by hand to inspect its output: spec 187 §2.1, spec 188 T003/T010, and this spec.

So the defects are **latent**. They would hit the first deployment built from this composition (#1015), not a running system. That argues
for fixing the part that needs no decision now, so #1015 starts from a correct base, and against spending a guard on the rest (Q1).

## Is the fix a decision?

### Volumes for postgres and rabbitmq: no

- **They were not left out on purpose.** The `isRunMode && !isE2ETests` gate dates from the scaffold (`6b2282ad`, 2026-05-26). Its
  header read: *"Test mode makes the containers ephemeral; dev mode pins persistent lifetimes + data volumes"*. It never mentioned publish
  mode. Spec 333 put `PersistentStack` inside the same run-mode gate, and discussed only run lanes. Spec 354 pinned the composition as it
  found it. No spec or ADR gives postgres or rabbitmq persistence to Helm.
- **They are what the locked decisions ask for.** §VI and rows 024/025 make this composition the source of the production charts. The
  retention periods in §Data Retention need a database that survives a restart.
- **They pick no deployment value.** The name is Aspire's default, as in the developer lane. The mount target is fixed by the integration
  and matches the pinned images: observed `PGDATA=/var/lib/postgresql/data` in `timescale/timescaledb:2.27.1-pg17`, and
  `HOME=/var/lib/rabbitmq` in `rabbitmq:4-management-alpine`. Storage class, size and backup are not expressed by the composition at all.
- **Spike (2026-12-14, reverted, not committed).** Two lines added `WithDataVolume()` under `!isRunMode`. The manifest then differed from
  develop's in exactly two places: `postgres.volumes` and `rabbitmq.volumes`. Each was one entry,
  `smartsentineleye.apphost-<hash>-{postgres,rabbitmq}-data`, at the targets above. No `RABBITMQ_NODENAME` appeared, so Aspire pins the
  node name in run mode only.
- **The one stateful container whose production persistence *is* stated elsewhere is Mosquitto** (F3), so it stays out.

### Keycloak: yes (Q1)

No spec or ADR settles any of these three:
- **Keycloak's database.** The scaffold header promised a `keycloak-db`, which was never built. Commit `7393711a` corrected the comment
  to *"Keycloak has none here"* (`AppHost.cs:6`).
- **Its hostname.**
- **Where TLS terminates for it.** The gateway is the TLS edge, but Keycloak is not behind the gateway. #2878's Q2 deferred *"how
  services reach Keycloak"* to #1015.

Putting Keycloak's database on the shared server would also spend ADR-0125's budget, which does not count Keycloak. The owner has deferred
the Keycloak production ADR to #1015.

### "Fail the publish explicitly": also a decision

- **Its merit:** it picks no deployment value.
- **It is the broader form of a guard the owner declined** on 2026-10-27, after spec 440 called a single publish-mode refusal *"a new,
  partial policy"*.
- **It would change what §VI's named production path does**, from emitting to refusing, until #1015 lands.
- **It would be partial.** Publish also emits the dev realm with `sslRequired: none` and the dev clients (#2878), a real Azure account
  (F1), Mosquitto's seeded password file (#3390) and no TLS anywhere (#1015). A refusal on Keycloak alone singles out one of five.
- **Its mechanism has a cost either way.**
  - **A throw during composition** makes `DistributedApplicationTestingBuilder.CreateAsync` throw for publish arguments. The `Publish`
    characterisation lane could then no longer render, and would have to become a refusal assertion. Replacing a characterisation lane
    weakens a gate, which the lane may not do on its own. US1's tests would also become unobservable.
  - **A refusal at publish time** keeps composition intact. It needs either Aspire's pipeline API, which is experimental and unverified
    on 13.6.5 (it would want a local pragma like `StackStatusReport.cs:96`), or `WithManifestPublishingCallback`, which covers only the
    legacy manifest route.
- **CI:** no job publishes, so only that snapshot lane notices either way.

## Q1: What happens to Keycloak in the publish composition? **Answered 2026-12-17: K-A, defer to #1015**

**Why the lane cannot settle it.** Every option either picks deployment values that no spec or ADR states, or sets a publish-mode policy
the owner has so far declined. ADR-0144: the lane implements decisions; it does not make them.

- **K-A (recommended): defer to #1015, and record the gap where a reader meets it.**
  - Add a two-line trap comment at the Keycloak declaration (US2).
  - Comment on #1015 with the three missing settings and the two observed refusals, cross-referenced from #2878.
  - #3328 closes with US1.

  *Why recommended:* it matches the owner's latest ruling on the adjacent question. The decisions it waits for are already #1015's. Nothing
  consumes the output meanwhile. Cost: the defect stays latent until #1015, where the rest of the production Keycloak work already sits.
- **K-B: make the publish refuse explicitly** until the deploy layer supplies Keycloak's settings. The owner would pick two things.
  - Scope: Keycloak only, or *"publish refuses until #1015"* for everything.
  - Mechanism: a composition throw, which replaces the Publish snapshot lane with a refusal assertion and moots US1's model test, or a
    publish-time step, which keeps both but rests on an experimental API.

  Sketched in plan and tasks §If Q1 = K-B.
- **K-C: configure Keycloak for production in publish mode.** This needs four decisions.
  - Where its database lives: the shared server, which amends ADR-0125, or a separate one.
  - Where its hostname comes from: a required parameter whose value is per deployment.
  - Where TLS terminates: at an edge, with `http-enabled` and `proxy-headers`, or at Keycloak, with key material.
  - What happens to every service's issuer, which follows `KC_HOSTNAME` (specs 089 and 120).

  That is an ADR, and the owner deferred it to #1015. **Not lane work**; the spec would be redrafted.

US1 stands unchanged under K-A and K-C. Under K-B with a composition-time throw, US1's model test and the manifest check cannot run.

---

Everything below specifies **US1**, plus **US2 for K-A**.

## User Scenarios & Testing

### User Story 1: A published Postgres and RabbitMQ keep their data across a restart (Priority: P1)

The composition that publish mode emits declares a data volume for the server that holds all nine contexts' databases, and for the
broker. A deployment built from it therefore keeps its audit, events, variables, layouts and queued messages when either container
restarts. The developer-only conveniences stay out of publish: the persistent lifetime, which is a DCP concept, and pgAdmin.

**Why this priority**: it is the half of the issue that needs no decision. It is also the more severe half: a restart of the published
postgres loses every context's data.

**Independent Test**: compose the AppHost in publish mode in memory and read the model (R1, R2, S1); then run the manifest publish and
diff its `resources` against develop's (phase 5).

**Acceptance Scenarios**:

```gherkin
Scenario: the publish composition gives both stores a data volume (happy path)
  Given the AppHost composed with --operation publish
  When the application model is built
  Then postgres mounts a named volume at /var/lib/postgresql/data
  And rabbitmq mounts a named volume at /var/lib/rabbitmq

Scenario: the developer conveniences stay out of publish
  Given the AppHost composed with --operation publish
  When the application model is built
  Then no resource carries a persistent container lifetime
  And there is no pgadmin resource

Scenario: the run lanes are untouched
  Given the Developer, EndToEndJob, IntegrationFixture and Unparseable lanes
  When each is composed
  Then each composes exactly what it composed before, annotation for annotation

Scenario: the emitted manifest gains the two volumes and nothing else
  Given the manifest publish run on develop and on this branch
  When the two manifests' resources are compared
  Then postgres and rabbitmq each gain one volumes entry at the targets above
  And no other resource differs
```

*Conflict, bad request, auth:* **not applicable.** No HTTP surface, no concurrent writer and no principal is involved. The nearest
"bad input" is the lane switches. The new gate reads `isRunMode` alone, so `PersistentStack`, `E2ETests` and `ScenarioSimulator` cannot
remove the publish volumes (Edge Cases).

### User Story 2 (only if Q1 = K-A): The Keycloak gap is written where a reader meets it (Priority: P2)

Someone reading the Keycloak declaration learns that publish mode runs Keycloak's production `start` with no database, hostname or HTTP/TLS
settings, and that Keycloak refuses to boot that way. #1015 carries the same facts, with the observed refusals.

**Why this priority**: it changes no behaviour. It stops the next reader from rediscovering the gap.

**Independent Test**: all five snapshot lanes and the persistence facts pass unmodified, so the comment moved nothing.

```gherkin
Scenario: the trap is stated at the declaration
  Given src/AppHost/AppHost.cs
  When a reader reaches the Keycloak resource
  Then a comment of at most two lines says publish mode runs `start` without database, hostname or HTTP/TLS settings, and that Keycloak refuses to boot without the last two
  And the composed model of every lane is unchanged
```

### Edge Cases

- **`PersistentStack=false`, `E2ETests=true` or `ScenarioSimulator=false` alongside `--operation publish`.** `StackLanes.cs:29` ANDs every
  run-lane switch with `isRunMode`, and the new gate is `!isRunMode`, so none of them changes the publish composition. `PersistentStack`
  was named for the end-to-end job (spec 333). It has no meaning in publish and is not given one.
- **RabbitMQ recreated rather than restarted.** RabbitMQ keeps its data under a node-name directory, `rabbit@<hostname>`. In the pinned
  image the hostname is the container id (observed). Aspire pins `RABBITMQ_NODENAME` in run mode only (spike; `Developer.snapshot.txt`
  rabbitmq `[9]`). So in publish the volume keeps the broker across a **restart** of the same container, but across **recreation** only if
  the deployment keeps the hostname stable. A StatefulSet does; a plain Deployment does not. **[ASSUMPTION] That is a deployment concern
  for #1015.** The lane sets no node name. Phase 5 observes both cases.
- **The volume name.** *(Corrected at phase 6.)* Aspire's default volume name embeds `AppHost:Sha256`. In **publish** mode Aspire 13.6.5
  sets that to the SHA-256 of the AppHost **project name** (`DistributedApplicationBuilder.cs`, about lines 349-358). Only in run mode does it
  hash the path. SHA-256 of `SmartSentinelEye.AppHost.csproj` begins `76733e3715`, which is the spike's hash. So the published names,
  `smartsentineleye.apphost-76733e3715-{postgres,rabbitmq}-data`, are **the same on every machine and checkout**, and cannot collide with a
  developer's path-hashed volumes. The real stability risks are two:
  - renaming the AppHost project file;
  - an Aspire change to that backward-compatibility logic.

  Either one gives a deployment a new, empty volume. S1 masks the hash (`AppHostCompositionCharacterisationTests.cs:231-236`), so no test
  would notice. Whether a publisher maps the name to a stable claim is #1015's. The lane does not choose a name. The comment at
  `AppHostCompositionCharacterisationTests.cs:212-214`, which says the hash comes from the project path, is true of run mode only, and this
  assumption was first taken from it.
- **A developer's existing persistent volumes.** The developer lane's code path is not touched, and its snapshot proves it.

## Requirements

### Functional Requirements

- **FR-001**: In publish mode, `postgres` MUST declare a data volume mounted at `/var/lib/postgresql/data`.
- **FR-002**: In publish mode, `rabbitmq` MUST declare a data volume mounted at `/var/lib/rabbitmq`.
- **FR-003**: Publish mode MUST still declare no persistent container lifetime on any resource, and no `pgadmin` resource.
- **FR-004**: The Developer, EndToEndJob, IntegrationFixture and Unparseable compositions MUST be unchanged, annotation for annotation.
- **FR-005**: No other resource's publish composition may change. That covers `keycloak`, `mosquitto`, `storage`, `mediamtx` and every
  project.
- **FR-006**: The change MUST introduce no deployment value: no volume name, size, storage class, node name, hostname or TLS setting.
- **FR-007** (K-A only): a trap comment of at most two lines at the Keycloak declaration states the publish-mode gap. It changes no behaviour.
- **FR-008**: Comments carry a short *why* only, with no spec, task or issue numbers in source (CLAUDE.md).

### Key Entities

None. The feature adds no data. It changes the application model the AppHost composes.

## Success Criteria

- **SC-001**: On develop, R1 fails by assertion and the Publish snapshot lane fails at line 40, both as plan §Phase 4a predicts. Both pass
  after the change, with no test edited after the red commit.
- **SC-002**: R2, the four run-mode snapshot lanes and the existing `AppHostStackPersistenceTests` facts pass before and after,
  **unmodified**.
- **SC-003**: The manifest diff from develop to the branch is exactly `postgres.volumes` and `rabbitmq.volumes` (phase 5).
- **SC-004**: Each counterfactual in plan §Counterfactuals turns exactly the predicted tests red.
- **SC-005**: The Release build is clean, with no new warnings, and `dotnet format --verify-no-changes` passes.

## Found while specifying (not this issue's scope)

- **F1: publish composes `storage` as a real Azure Storage account**, which contradicts ADR-0155. ADR-0155 (`:57-64`) says
  `RunAsEmulator()` *"forces container-based emulation in every execution mode … including a future `aspire publish`"*. In fact
  `Publish.snapshot.txt:124-129` has no `EmulatorResourceAnnotation` and no container image (Developer has both, `:184` and `:188`). The
  manifest publish emitted `storage` as `azure.bicep.v0` plus a `storage.module.bicep` declaring
  `Microsoft.Storage/storageAccounts@2024-01-01` with SKU `Standard_GRS`. That is a cloud dependency constitution §I forbids. Fixing it
  means choosing the production object store, which ADR-0155 explicitly deferred. **Filed as #3435** (not `agent:ready`).
- **F2: ADR-0033 and ADR-0029 list a gate that does not run.** ADR-0033:33 and ADR-0029:24 list a "Container smoke" CI gate running
  `aspire publish --target k8s`. `ci.yml` has no such job. The record claims a gate nothing runs. The lane cannot amend an ADR; report it
  to the owner.
- **F3: Mosquitto has no volume in publish either.** It stays out because its production persistence is stated elsewhere: the
  hand-written values sketch (`deploy/helm/mosquitto/values.yaml`, `persistence.enabled: true`, `5Gi`; spec 006, ADR-0095). Its
  production conf is #3390.

## Assumptions

- **[ASSUMPTION]** The default volume name, which is stable across machines in publish (Edge Cases), is acceptable until #1015 decides how volumes map to claims. Its risks are an AppHost project rename and an Aspire change to the publish hash.
- **[ASSUMPTION]** RabbitMQ node-name stability across recreation is a deployment concern (Edge Cases). Phase 5 records the behaviour; it
  does not change it.
- `DistributedApplicationTestingBuilder.CreateAsync` composes publish mode in memory without writing output. The Publish snapshot lane has
  relied on this since spec 354.
- The issue's board gate was not re-verified from here: `gh issue view --json projectItems` returned `[]`, and the token lacks
  `read:project`. The orchestrator picked #3328 from Project #13.

## Out of scope

Keycloak's database, hostname, TLS and volume (Q1). The Mosquitto volume (F3). Azure storage in publish (F1). ADR-0033's record (F2).
RabbitMQ's node name. The production realm (#2878). The Kubernetes publisher and charts (#1015). Any change to the run lanes.
