# Tasks: A client created at runtime names its holder, and a test says so

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) (D4's test table is normative) | **Issue**: #3308. Feature-level issue
only; no per-task issues. **Board gate**: `gh issue view 3308 --json projectItems` answered `[]` on 2026-12-10, which may only mean the
token lacks `read:project`. Before phase 4 the orchestrator confirms #3308 is on Project #13
(`gh project item-list 13 --owner smartsolutionslab --limit 2000`) and adds it if not.

**Lane**: autonomous (ADR-0144). **Engineer**: backend-engineer (T004, comment only); test-writer (T002–T003). **Phase 4a colour:
characterisation, observed green** (spec A3). The orchestrator proposed red, but nothing is missing, so a red could only be
manufactured. **Red is still the loud path**: if T002 arrives red, stop and follow plan D6 (spec FR-007), and tell the orchestrator,
because the colour changes. **Security-sensitive** (tokens, WHEP admission, idempotency scope): phase 6 runs `security-reviewer` and
`/security-review` as well as `backend-reviewer` and `/code-review`.

**Never touched**: every client representation, `KeycloakScopeBundles`' members, `smart-sentinel-eye-realm.json`, any endpoint, and
every test named under plan "Must pass unmodified". One Aspire stack per machine, stopped before building, and never a stack you did not
start. `dotnet build -c Release` before pushing. Conventional Commits, no `Co-Authored-By`, never `--no-verify`.

Format: `[ID] [P?] [Story] Description`. `[P]` = disjoint files from every other `[P]` task in the same phase.
Stories: US1 enrolled kiosk (sub, WHEP, attributed write); US2 device and webhook.

## Phase 1 — Setup

- [x] **T001** [Setup] (test-writer) Baseline, green, on the unchanged tree: `dotnet test tests/Identity.Application.Tests --filter
      "FullyQualifiedName~RuntimeClientAudienceTests|FullyQualifiedName~ClientRegistrationOrderCharacterisationTests|FullyQualifiedName~RotateWebhookClientOrderCharacterisationTests|FullyQualifiedName~EnrollKioskCommandHandlerTests"`,
      `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~KioskScopeParityTests|FullyQualifiedName~RealmIdentityTests"`, and
      `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~RevokedTokenRefusedIntegrationTests|FullyQualifiedName~TokenAttributionIntegrationTests"`.
      Record the counts. These are the "must pass unmodified" set. Depends on nothing.

## Phase 2 — Foundational

None. No Shared.Kernel, Shared.Contracts, AppHost or Aspire resource changes, so nothing blocks a fan-out. The slice is too small to
split further: T002 and T003 write the same file.

## Phase 3 — US1 (P1): an enrolled kiosk's token names its holder, opens a stream, makes an attributed write

**Independent test**: spec US1.

- [x] **T002** [US1] (test-writer, **characterisation, observed green**) Create
      `tests/Integration.Tests/Identity/RuntimeClientSubjectIntegrationTests.cs` with plan D4's helpers and its three kiosk facts:
      `An_enrolled_kiosks_token_names_its_own_service_account_as_its_subject`,
      `An_enrolled_kiosks_token_is_admitted_by_the_whep_gate_and_a_tampered_one_is_not`,
      `An_enrolled_kiosks_keyed_event_write_is_attributed_rather_than_refused`.
      **In the same commit**, append `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Identity.RuntimeClientSubjectIntegrationTests.`
      to `tests/Integration.Tests/ci-shards/shard-3.filter` (one line; the coverage guard fails otherwise). As built: shard 1, then the least-filled shard.
      Run on the Aspire stack and return the **verbatim passing output**. **If any fact is red, stop**: return the red output verbatim
      and do not continue to T003. Plan D6 applies. Depends on T001.

## Phase 4 — US2 (P2): device and webhook clients name their holder too

**Independent test**: spec US2.

- [x] **T003** [US2] (test-writer, **characterisation, observed green**) Add to the same class
      `A_registered_devices_token_names_its_own_service_account_as_its_subject`,
      `A_rotated_webhook_clients_token_names_its_own_service_account_as_its_subject`,
      `A_rotated_webhook_clients_keyed_event_write_is_attributed_rather_than_refused`.
      Same run-and-return rule and the same red stop as T002. Not `[P]` with T002: same file. Depends on T002.

## Phase 5 — The reason, where it was misread

- [x] **T004** [US1] (backend-engineer, comment only) Add plan D5's two-line *why* after `GroupsScope` in
      `src/Identity/Application/KeycloakAdmin/KeycloakScopeBundles.cs`. At most two lines; names `RuntimeClientSubjectIntegrationTests`;
      no spec, task or issue number (FR-005). No member, signature or value changes. Commit as `docs(identity): …`.
      Depends on T003 (the test it names must exist).

## Phase 6 — Verify and close

- [x] **T005** (backend-engineer) `dotnet build -c Release` clean (analyzers are errors). Re-run T001's commands plus
      `RuntimeClientSubjectIntegrationTests`: all green, and `git diff origin/develop -- tests/Identity.Application.Tests
      tests/Architecture.Tests tests/Integration.Tests/Identity/RevokedTokenRefusedIntegrationTests.cs
      tests/Integration.Tests/Identity/TokenAttributionIntegrationTests.cs` is empty (FR-006). Check that `git diff --stat origin/develop`
      matches SC-004 exactly. Depends on T004.
- [ ] **T006** (orchestrator, phase 5 and 7) The verification note and the PR body quote T002 and T003's green output as the
      characterisation evidence (ADR-0144). They state `Phase 4a: characterisation, not red — premise P4 refuted` with the spec's P4
      evidence (spec 042 R2/R3 and CI run 43733380335 shard 3), and `Latency: N/A — no §IV leg; /streams/authorize is admission, not
      media`. The PR body uses `Closes #3308`. The PR body, or a comment on #3308, records that the suggested fix was declined and why
      (spec A1), and that option A remains available as a separate issue. Depends on T005.

## Contingency — only if T002 or T003 is observed red (plan D6)

Not executed on the expected path. Listed so the lane does not improvise.

- [ ] **C001** (test-writer, **red**) The three unit facts of plan D6.2 in
      `tests/Identity.Application.Tests/KeycloakAdmin/RuntimeClientAudienceTests.cs`. Each is red because `DefaultClientScopes` lacks
      `"sse-identity"`. T002/T003's red output is kept as the integration-level evidence.
- [ ] **C002** (backend-engineer) Option A with B's factory: `KeycloakScopeBundles.IdentityScope = "sse-identity"`, and one
      `ForRuntimeClient(bundle)` returning `[.. bundle, IdentityScope, AudienceScope, GroupsScope]`, used by
      `EnrollKioskCommandHandler`, `RegisterDeviceCommandHandler` and `RotateWebhookClientCommandHandler`. Re-baseline the three exact
      lists (plan D4) in a separate, declared commit. Depends on C001.
- [ ] **C003** (orchestrator) File a follow-up issue to reconcile clients enrolled before the fix (plan D6.4). Do not fold it in.

## Dependencies

```
T001 → T002 → T003 → T004 → T005 → T006
              (red at T002/T003 → C001 → C002 → T005, plus C003)
```

There is no parallel fan-out. Every task after T001 either shares T002's file or needs it to exist.
