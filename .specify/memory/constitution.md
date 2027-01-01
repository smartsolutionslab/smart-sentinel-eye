# Smart Sentinel Eye Constitution

> Professional camera management system for industrial production fabs.
> Runs 24/7. On-prem first, cloud-ready.

This constitution captures the non-negotiable principles and constraints for
Smart Sentinel Eye. Every spec, plan, task, and pull request must be
consistent with it. Amendments require an explicit ADR entry in
`docs/adr/` and a version bump below.

**This document states rules and the current state, nothing else** (ADR-0214). Why a
rule exists is in the ADR it cites; what it said before is in git.

---

## Core Principles

### I. On-Prem First, Cloud-Ready (ADR-006)

Every service ships in a configuration that runs fully self-contained on
premises. A deployment serves **one or more fabs** (ADR-0159) and needs nothing
outside them. Those fabs **may be at different sites**, so a deployment may
cross the operator's own WAN between them — that is inside the self-contained
boundary; the internet is not. The system must be operable with **no outbound internet
dependency** — no SaaS auth, no cloud telemetry, no cloud DB.

The cloud control plane is a **v2 additive layer**. Any v1 design that
would require the cloud to function — even for setup, license check, or
configuration — is rejected.

**How to apply:** every config-bearing service uses typed Guid v7 identifiers (ADR-0039)
and versioned config writes. Domain events are durable. A future cloud-sync
layer is therefore additive, not a rewrite. Configuration that is identical
across fabs lives in source-of-truth templates; per-fab divergence is
explicit.

### II. Domain-Driven Design with Value Objects (ADR-001)

The system is modelled as bounded contexts with explicit ubiquitous
language. **Value objects are the default.** A type does not appear on a
domain model if it is (ADR-0139, as amended by ADR-0140):

- **a C# predefined type** — any type with a language keyword spelling:
  `bool`, `byte`, `sbyte`, `char`, `decimal`, `double`, `float`, `int`,
  `uint`, `nint`, `nuint`, `long`, `ulong`, `short`, `ushort`,
  `string`, `object`; or
- one of these BCL types: `Guid`, `DateTime`, `DateTimeOffset`,
  `DateOnly`, `TimeOnly`, `TimeSpan`, `Uri`.

The first bullet is a category: a type is banned by *having* a keyword,
whether or not it is spelled out above.

- A `CameraIdentifier` is not a `Guid`; a `Percentage` is not a `double`; a
  `Timestamp` knows whether it is `source` or `ingestion` time-based.
- **What is bound:** members that carry state — properties, record
  components, and the constructor or factory parameters that set them.
  Values a domain model *computes* (`IsRevoked`, `Contains(...)`,
  `CompareTo`) are outside the rule.
- **Four exemptions, and no others:**
  1. `ApiError`'s `Code` and `Message`, a serialization contract (ADR-0089).
  2. Opaque captured payloads: exempt from being *parsed*, not from having
     a type.
  3. A value object's own backing values, all of them in a composite like
     `GridPosition(int Row, int Col)`. An identity reference is never a
     backing value, and neither is a primitive an aggregate holds to
     construct a value object from.
  4. `Shared.Contracts`, a wire format.

  Anything else requires amending this section.
- Aggregates are small and protect invariants.
- CQRS and event sourcing are tools, not defaults. Use them only when a
  context's invariants demand replayability or strict read/write
  separation. v1 candidates: Overlays, Automation.

### III. Bounded Context Isolation (ADR-016, ADR-027)

Nine bounded contexts:

1. **Camera Catalog** — registration, configuration, capabilities, health.
2. **Stream Distribution** — the SFU, WebRTC fan-out, playout alignment
   against the SFU's clock (ADR-0128).
3. **Layout & Composition** — display devices, layout templates,
   multi-monitor video walls, live composition state.
4. **System Variables** — typed variables, defaults, value-change history.
5. **Event Ingestion** — event-type registry, REST, webhook and MQTT
   ingress, strict/discovery admission per source.
6. **Overlay Designer** — overlay primitives, AEL-bound expressions,
   draft → preview → publish lifecycle.
7. **Automation** — declarative rules + AEL conditions; commands only,
   never direct mutations of other contexts.
8. **Identity & Authorization** — Keycloak federation, kiosk enrolment,
   scopes and fab membership.
9. **Audit & Observability** — central audit of config writes, ingested
   events, variable changes; OpenTelemetry collection.

**Rules:**

- No bounded context references another context's projects directly.
  Cross-context communication is **only** through `Shared.Contracts`
  (versioned RabbitMQ messages and HTTP DTOs).
- `Shared.Kernel` holds language-level value-object types and result
  abstractions — nothing domain-specific.
- Boundaries are enforced by `NetArchTest` rules in the test project.
  A violating PR cannot merge.

### IV. The Latency Budget Is Sacred (ADR-015, ADR-0176)

End-to-end SLO: **event arrival → overlay rendered ≤ 800 ms**.

**The overlay is not frame-synced** (ADR-0129). A label is layered over the
video and *aged* to match its picture: held back by its own tile's measured
frame age, so both describe about the same moment.

**Which way buffering moves it.** The picture is `buffer + processing` old, so
anything that adds playout buffer makes the picture older. Aged labels move
*with* the buffer, so the pairing survives, but the added buffer is spent from
this budget.

Sub-budgets (any leg breaching its budget triggers an ADR-class review):

| Leg | Budget |
|---|---|
| Camera → SFU (RTP ingest) | ≤ 80 ms |
| SFU → kiosk (decode) | ≤ 120 ms |
| Presentation buffer (playout alignment) | ≤ 200 ms |
| Event → overlay state (RabbitMQ + projection) | ≤ 200 ms |
| Overlay composite + render | ≤ 50 ms |
| Headroom | ≤ 150 ms |

Every PR that touches the event-to-overlay path must cite which leg it
affects and demonstrate the budget still holds.

**Camera → SFU assumes a site-local camera** (ADR-0159). A camera reaching its
SFU across the inter-site WAN is justified against this section like any other
breach.

**Which legs are built, and which are watched** (ADR-0117). §VII binds the
implemented ones.

| Leg | Implemented | Measured | Dashboard |
|---|---|---|---|
| Camera → SFU | yes | **no** — watched, not measured | no |
| SFU → kiosk decode | yes | **in part** — receive-to-decoded only | no |
| Presentation buffer (playout alignment) | yes | **recorded, not yet observed** | no |
| Event → overlay state | yes | **82–234 ms (dev) / 57.6–75 ms (CI)** — one bracket for this leg and overlay composite + render together | no |
| Overlay composite + render | yes | yes | no |
| Headroom | n/a — arithmetic remainder | n/a | n/a |

What the *Measured* column may say:

- **yes** — a person has read the figure in the sink.
- **in part** — the figure covers less than the leg and carries no budget. For
  decode, the browser cannot see when the SFU sent a frame, and an estimate is
  not a measurement (ADR-0128).
- **recorded, not yet observed** — the figure reaches the sink, and nobody has
  read it off a running wall (issue 1714).
- **recorded, not yet readable** — the figure cannot be reached from outside its
  process. No leg is in this state today.
- **no** — no instrument exists. The pinned MediaMTX publishes no timing for
  camera ingest; tests fail when ingest stops (ADR-0197).

**All legs being built does not mean the 800 ms hold.** The event bracket covers
250 ms of the budget, and the path has never been measured as a whole (ADR-0176,
issue 1714). Inter-display synchronisation is unbuilt and out of scope (ADR-0128).

Keep this table current. A leg recorded as unbuilt after it is built would
exempt itself from §VII by clerical error, and a leg recorded as measured before
anyone has read its figure claims a discharge nobody earned.

### V. Spec-Driven Development (ADR-003)

No implementation without a spec. The workflow is:

```
/speckit-constitution  (this document; updates only via ADR)
/speckit-specify       per feature → spec.md
/speckit-clarify       (optional) resolve open questions
/speckit-plan          → plan.md with technical approach
/speckit-tasks         → tasks.md with ordered, atomic tasks
/speckit-implement     → execute tasks; PRs trace back to tasks
```

The GitHub Project board carries one issue per feature, not per task. Every PR
references the relevant spec, task or issue. Specs live in `specs/`; ADRs live in
`docs/adr/`.

### VI. .NET Aspire Is the Composition Root (ADR-024)

All runtime resources — services, Postgres, RabbitMQ, Keycloak, the
object store, Mosquitto, MediaMTX, the React apps — are declared in the
`AppHost` project using `Aspire.Hosting.*` integrations.

- **Dev:** `aspire run` starts the full stack.
- **Prod:** **one deployment per installation, serving one or more fabs**
  (ADR-0159) — one AppHost composition, one Keycloak realm, one instance of
  each service (ADR-0153). The intended path is `aspire publish` to Helm charts
  for k3s (ADR-025); **it has never been run** (ADR-0130, issue 1015).
- **"Per fab" in this constitution never means the deployment.** A fab is a
  **data scope** — every fab-scoped record carries one, and access follows
  the caller's fab groups, of which a principal may hold several (ADR-0114,
  ADR-0145). Where a constraint is bound to the cameras' location — the OT
  VLAN, the PTP grandmaster — "per fab" means **per site**.
- Aspire integrations are preferred over ad-hoc configuration. If a
  resource lacks an Aspire integration, wrap it as a custom resource in
  the AppHost rather than configuring it out-of-band.

### VII. Observability Is Non-Negotiable (ADR-026, ADR-0117, ADR-0118)

Every service auto-instruments traces, metrics, and logs through
OpenTelemetry (provided by Aspire defaults).

- Telemetry reaches **one sink per environment** (ADR-0118). Development
  and CI: the Aspire dashboard, fed by the OTLP exporter Aspire injects.
  Production: deferred until there is a production deployment to attach
  a sink to, and decided with that work.
- Latency-budget dashboards (per ADR-015) are mandatory for every
  **implemented** leg. A leg whose code path exists and has no dashboard
  cannot ship further work; a leg not yet built is **not yet subject**,
  and the obligation attaches to whichever spec builds it. A figure readable
  in the development sink satisfies this (ADR-0117, addendum). The state of
  each leg is recorded in §IV.

### VIII. Safe by Default at Trust Boundaries

- **External events.** Rejected deliveries are **dead-lettered** with payload
  and error, audit-only and never fanned out. Admission is set per
  `(fab, Source)` pair:
  - **undeclared** — open: an event of an unregistered type is stored and
    fanned out;
  - **`discovery`** — such an event is held in the dead-letter table, reason
    `UnknownEventType`; registering the type promotes the fab's held rows;
  - **`strict`** — such an event is refused at the door.

  Schema validation of known types does not exist yet (issue 2326).
- **Kiosks** sign in through the authorization-code flow (ADR-0131). An ordinary
  kiosk uses the shared client `kiosk-web`; a wall display uses `kiosk-wall`,
  which carries read scopes only and a grant that outlives the session
  (ADR-0181). `POST /kiosks/enroll` mints device-bound credentials, with the
  secret revealed once per idempotency key (ADR-0142); **the kiosk app does not
  use them**, and no device runtime is built (ADR-0202). Kiosk-bound operator
  elevation and PTZ are not built.
- **Cameras** are reached only by the SFU; no other service opens a
  connection to one, and that much is enforced in code. The OT VLAN split and
  the dual-NIC bridge are deployment properties this repository cannot verify
  (ADR-013, ADR-0130).
- **Authorization** is enforced by scope checks at every endpoint, plus
  fab-group membership, through the seam in §IX (ADR-023, ADR-0183).

### IX. Forward-Compatible Strategy Interfaces

For features explicitly scoped for evolution, define a strategy
interface in v1 so v2 can land without breaking changes.

| Feature | v1 implementation | Strategy interface | v2 candidate |
|---|---|---|---|
| Rule engine | Declarative + **AEL** (ADR-020, ADR-0130) | **`IRuleEngine`** (ADR-0178) | Visual workflow (n8n / Node-RED) |
| Authorization | **Scopes + fab groups** (ADR-023, ADR-0130) | **`IAuthorizationDecisionPoint`** wraps the fab guard; the scope policy routes through it; the fab guard's call sites, the WHEP hook, webhook delivery and the audit post-query check do not yet (ADR-0183) | ABAC via OPA / Cedar |
| Camera adapter | **RTSP only** — ONVIF deferred (ADR-005, ADR-0178) | **Absent** (issue 1973) | Vendor SDKs (Axis VAPIX, Hikvision, …) |
| Observability sink | **Aspire dashboard** (ADR-0118) | n/a — one sink by decision | Production sink, deferred |

---

## Technology Stack (Locked)

### Streaming

- **Protocol:** WebRTC end-to-end (ADR-004), MediaMTX acts as the SFU.
- **Codec strategy:** RTP passthrough where camera output is
  WebRTC-compatible; GPU transcode (NVENC / Quick Sync) only when
  forced. Sizing: ~1 NVENC-class GPU per 50–100 transcodes (ADR-011).
- **Scaling:** Horizontal shard-by-camera. Coordinator owns the
  cam→SFU map. Failover ≤ 5 s (ADR-012). **Unbuilt**: there is one SFU
  (issue 1974).
- **Camera protocols:** RTSP. ONVIF is deferred until a customer needs
  discovery (ADR-005, ADR-0178); its two security questions (who may touch
  the camera network, how a probe is attributed to a fab) are unanswered
  and need their own ADR first.
- **Time sync:** PTP (IEEE 1588) grandmaster per fab (ADR-014), for fab-wide
  correlation and inter-display sync. NTP is fallback only and triggers
  `time_uncertain` flags. The presentation-buffer leg does not depend on PTP
  (ADR-0128).

### Backend

- **.NET 11**, ASP.NET Core, **.NET Aspire** (ADR-024, ADR-0209).
- **PostgreSQL** as default persistence (ADR-009). **TimescaleDB** is
  permitted in time-series-shaped contexts; current use is
  AuditObservability (ADR-0101).
- **S3** for object storage, with VersityGW as the store that is tested
  against (ADR-0213); the operator of a deployment supplies the store
  (ADR-0207). The event archive and the audit archive use it. Snapshots and
  recording remain future uses.
- **Marten** is permitted for event-sourced contexts and used nowhere; no
  context has yet justified it (ADR-0130).
- **RabbitMQ** for both internal and external messaging (ADR-010).
- **Keycloak** for identity (ADR-007), federated to customer SSO when
  required.

### Frontend

- **React** + **TypeScript**, **Vite** dev server, registered as an
  Aspire JS resource. Browser-only — no native client. Target browsers:
  evergreen Chromium-based (Chrome, Edge). Required: WebRTC with
  `RTCRtpReceiver.jitterBufferTarget`, and `getStats` reporting
  `inbound-rtp` jitter-buffer and processing counters (ADR-0128).

### Operations

- **k3s + Helm** in production (ADR-025). Pilot also uses k3s
  (single-node if needed) to keep one toolchain.
- **Argo CD / Flux** for v2 cloud-pushed releases per deployment (ADR-0159).
- **GitOps:** every deployment has its own deployment branch / values file
  (ADR-0159).

---

## Non-Functional Requirements

### Scale

- Pilot: 20 concurrent cameras.
- Production target: 250 concurrent cameras **per deployment**, shared by
  the fabs it serves (ADR-0159).
- Recording / replay: **out of scope for v1**, but architecture must
  not preclude it (an object store is provisioned; presentation timestamps
  are persisted).

### Availability

- **24/7 operation. Rolling updates are zero-downtime.** An aspiration, not a
  discharged requirement (ADR-0153): no deployment artefact exists to perform a
  rolling update, and `/health` is a liveness signal by choice (ADR-0154).
- **SFU failover ≤ 5 s.** Not discharged: there is one SFU (issue 1974).
- **One instance per service** (ADR-0153). Most contexts hold per-instance state
  that a second replica corrupts, and the gateway's rate limiter is in-process. A
  service earns a second instance by resolving that state and by a test that
  **runs two instances and fails without the fix**.
- **A wall of 20 kiosks rebooting must come up unattended.** Not discharged: the
  mechanism exists, and twenty screens and a real power cut have never been
  tested.
  - A wall survives an identity-service outage without anybody walking to it. A
    screen the provider *refuses* says so and shows no credential field (ADR-0133).
  - A screen configured as a wall holds a grant that outlives the session. Only
    the wall accounts hold that privilege, by name (ADR-0181). An unused grant
    ends after 30 days.
  - Any other screen returns from a restart while its session lives — 30 minutes
    idle, 10 hours regardless — and needs a person after that (ADR-0131,
    ADR-0198).
  - **These session figures are provider defaults the realm file does not set.**
    A test on the running provider fails when the browser clients no longer renew
    inside the idle window; nothing else notices a provider upgrade that moves them.
  - The device-bound credentials of `POST /kiosks/enroll` cannot be used from a browser,
    which has no secure store, and no device runtime is built (ADR-0202).

### Security

- Cameras on isolated OT VLAN; the SFU is the only bridge.
- Token-bound, short-lived credentials. No long-lived secrets in
  browsers. The wall grant of ADR-0181 departs from this.
- All inbound external events schema-validated at the boundary. Not discharged
  for registered event types (issue 2326).
- All admin and config writes appear in the audit log.

### Data Retention (default; customer-overridable)

- Audit log: **365 days** hot in Postgres, then archived to the object store.
- Event log (ingested): **90 days** hot in Postgres, then archived.
- Variable-change history: **180 days** in Postgres.
- Metrics: whatever the chosen sink provides (ADR-0118). In dev and CI that is the
  Aspire dashboard's in-memory window. A real policy is owed once there is a
  production sink.

---

## Development Workflow

### Repository (ADR-027)

Single monorepo, single solution `SmartSentinelEye.slnx`. Per-context folders use
the Clean Architecture split (`Domain` / `Application` /
`Infrastructure` / `Api`).

```
smart-sentinel-eye/
├── src/                     bounded contexts + shared + AppHost
├── apps/                    React frontends + shared package
├── tests/                   unit, integration, arch tests
├── e2e/                     Playwright
├── deploy/helm/             Helm charts
├── specs/                   Spec-Kit specs per feature
├── docs/adr/                one ADR per decision
└── .specify/                Spec-Kit machinery, this document
```

### Testing

- **New behaviour:** TDD red-green-refactor. The test is written first,
  is **observed failing**, and that failure is quoted in the PR body.
  Domain, application and infrastructure alike (ADR-0139).
- **Behaviour-preserving refactors:** the inverse obligation. Covering
  tests must exist and be green *before* the change, and stay green
  throughout. **A red test during a refactor is a regression, not a
  step.** Where a path being changed has no covering test, one is added
  first, while the old shape still compiles.

  These are two obligations, not one rule with an exception.
- **Integration:** against real Postgres + RabbitMQ + Keycloak via the
  Aspire AppHost in test mode (the `AspireFixture`); no Testcontainers —
  CI runs the same fixture (Docker required on the runner). See ADR-0103.
- **Architecture:** `NetArchTest` rules enforce bounded-context
  boundaries. A failing arch test blocks merge.
- **Latency:** synthetic load tests covering the 250-camera target.
- **Waiting:** a test waits for a *condition*, never for a *count*. Poll the
  condition against a wall-clock deadline; the deadline is a failure bound, not a
  wait (ADR-0150).

### Code Review and Merging

- Every PR has a linked spec or task (Spec-Kit ID or GitHub issue).
- PRs touching the event-to-overlay path must cite the latency budget
  legs they affect.
- `ultrareview` runs on PRs that touch security boundaries (Identity,
  Event Ingestion, Stream Distribution).

---

## Governance

This constitution supersedes ad-hoc contributing guidelines. Conflicts
between this document and another doc are resolved by amending one of
the two — never by ignoring it.

**Amendments** require:

1. An ADR entry in `docs/adr/NNNN-*.md` describing the change, the
   reason, and what it supersedes.
2. A PR that updates this constitution and bumps the version below.
3. Approval by the architecture lead.

**Complexity must be justified.** A context proposing CQRS, event
sourcing, an additional dependency, or a deviation from the locked
stack must include an "Alternatives Considered" section in its spec
and explicitly map back to the principles above.

**Decision history.** The Q&A rounds that produced this constitution
yielded ADRs 001–027. They are reproduced in
`docs/adr/0000-initial-decisions.md` for reference and supersede any
contradicting tribal knowledge.

---

**Version:** 1.18.0 | **Ratified:** 2026-05-25 | **Last Amended:** 2027-01-01

**Amendments.** One line each; the reasoning is in the ADR, the old text in git.

| Version | Change | ADR |
|---|---|---|
| 1.18.0 | History leaves this document; facts that later ADRs replaced are corrected | 0214 |
| 1.17.0 | The archive speaks S3 | 0213 |
| 1.16.0 | The backend runs on .NET 11 | 0209 |
| 1.15.0 | The rule engine seam exists | 0178 |
| 1.14.0 | A session-bound screen drops out at the ten-hour ceiling | 0198 |
| 1.13.0 | Camera → SFU is not measured | 0197 |
| 1.12.0 | The authorization decision point exists | 0183 |
| 1.11.0 | The founding audit's residue is closed by ruling | 0178 |
| 1.10.0 | §IV records a partial latency bracket | 0176 |
| 1.9.0 | "Per fab" stops meaning the deployment | 0159 |
| 1.8.0 | A kiosk secret is revealed once per idempotency key | 0142 |
| 1.7.0 | §II's banned set becomes a category | 0140 |
| 1.6.0 | §IV withdraws the frame-synchronisation claim | 0129 |
| 1.5.0 | The founding decisions audited | 0130 |
| 1.4.0 | The presentation buffer is built | 0128 |
| 1.3.0 | The presentation buffer uses playout alignment, not PTP | 0128 |
| 1.2.0 | One telemetry sink per environment | 0118 |
| 1.1.0 | The dashboard rule binds implemented legs only | 0117 |
