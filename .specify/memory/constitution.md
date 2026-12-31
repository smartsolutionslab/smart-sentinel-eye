# Smart Sentinel Eye Constitution

> Professional camera management system for industrial production fabs.
> Runs 24/7. On-prem first, cloud-ready.

This constitution captures the non-negotiable principles and constraints for
Smart Sentinel Eye. Every spec, plan, task, and pull request must be
consistent with it. Amendments require an explicit ADR entry in
`docs/adr/` and a version bump below.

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

**How to apply:** every config-bearing service uses idempotent IDs (ULIDs)
and versioned config writes. Domain events are durable. A future cloud-sync
layer is therefore additive, not a rewrite. Configuration that is identical
across fabs lives in source-of-truth templates; per-fab divergence is
explicit.

### II. Domain-Driven Design with Value Objects (ADR-001)

The system is modelled as bounded contexts with explicit ubiquitous
language. **Value objects are the default.** A type does not appear on a
domain model if it is (ADR-0139, as amended by ADR-0140):

- **a C# predefined type** — one with a language keyword spelling:
  `bool`, `byte`, `sbyte`, `char`, `decimal`, `double`, `float`, `int`,
  `uint`, `nint`, `nuint`, `long`, `ulong`, `short`, `ushort`,
  `string`, `object`; or
- one of these BCL types, which carry no domain meaning on their own:
  `Guid`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`,
  `TimeSpan`, `Uri`.

**The first bullet is a category, not a list.** The keywords are spelled
out to be read, but a type is banned by *having* a keyword — so `short`
is banned without anyone having to remember it. That distinction is the
whole amendment: ADR-0139 named nine types on 2026-09-02 and omitted
`short` while banning `int` and `long`, which made a bare numeric
primitive legal by clerical accident. Before that it was three examples,
and a rule illustrated rather than stated is one every reader draws
differently — 9 `string` and 26 `DateTimeOffset` properties had
accumulated on aggregates before anyone counted.

- A `CameraId` is not a `Guid`; a `Percentage` is not a `double`; a
  `Timestamp` knows whether it is `source` or `ingestion` time-based.
- **What is bound** (ADR-0140): members that carry state — properties,
  record components, and the constructor or factory parameters that set
  them. **Not** values a domain model *computes*: `IsRevoked` and
  `Contains(...)` returning `bool`, or `CompareTo` returning `int`, are
  outside the rule, not exemptions to it.
- **Four exemptions, and no others** (ADR-0139, ADR-0140): `ApiError`'s
  `Code` and `Message`, a serialization contract (ADR-0089); opaque
  captured payloads, exempt from being *parsed*, not from having a type;
  a value object's own backing **values** — plural, so a composite like
  `GridPosition(int Row, int Col)` is exempt in all of them; the exemption
  reaches a value object's own components and stops there, and **an
  identity reference is never one of them** (`GridPosition` *is* its two
  ints; a `HighlightOverlay` action is not the overlay it points at); and
  `Shared.Contracts`, a wire format. Anything else requires amending
  this section, not a local judgement call — an aggregate holding a
  primitive it *constructs* a value object from is a breach, not a
  backing value, and reading it as one is how `Tile.Row`/`Tile.Col`
  survived a survey that had already looked at them.
- Aggregates are small and protect invariants.
- CQRS and event sourcing are tools, not defaults. Use them only when a
  context's invariants demand replayability or strict read/write
  separation. v1 candidates: Overlays, Automation.

### III. Bounded Context Isolation (ADR-016, ADR-027)

Nine bounded contexts:

1. **Camera Catalog** — registration, configuration, capabilities, health.
2. **Stream Distribution** — SFU pool, shard coordinator, WebRTC fan-out,
   playout alignment against the SFU's clock (ADR-0128).
3. **Layout & Composition** — display devices, layout templates,
   multi-monitor video walls, live composition state.
4. **System Variables** — typed variables, defaults, value-change history.
5. **Event Ingestion** — event-type registry, REST + AMQP ingress,
   schema validation, hybrid strict/discovery model per source.
6. **Overlay Designer** — overlay primitives, AEL-bound expressions,
   draft → preview → publish lifecycle.
7. **Automation** — declarative rules + AEL conditions; commands only,
   never direct mutations of other contexts.
8. **Identity & Authorization** — Keycloak federation, kiosk enrolment,
   RBAC enforcement through `IAuthorizationDecisionPoint`.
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

**The overlay is not frame-synced, and no longer claims to be** (ADR-0129).
A label is layered over the video rather than composited into a frame, so it
cannot be paired with the frame whose instant it describes — that needs a clock
shared between the camera and the event source, which is PTP hardware this
system does not have. **A label is instead *aged* to match its picture**: held
back by its own tile's measured frame age, so both describe about the same
moment.

**Which way buffering moves it.** The picture is `buffer + processing` old, so
**anything that adds playout buffer makes the picture older** — spec 045's wall
alignment does exactly that, and widened this gap before it was noticed. Aged
labels move *with* the buffer, so the pairing survives. **Any future change that
adds buffer should read this paragraph before assuming it is free.**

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

**Camera → SFU assumes a site-local camera** (ADR-0159). A deployment may
span sites, but the ≤ 80 ms leg was set for a camera and its SFU on the same
site. A camera reaching its SFU across the inter-site WAN is outside that
assumption and is justified against this section like any other breach.

**Which legs are built, and which are watched** (ADR-0117). §VII binds
the implemented ones; a leg not yet built is not yet subject, and this
table is where that claim lives so it cannot be an unnoticed absence.

| Leg | Implemented | Measured | Dashboard |
|---|---|---|---|
| Camera → SFU | yes | **no** — not measurable from the SFU as configured; see below | no |
| SFU → kiosk decode | yes | **in part** — receive-to-decoded only; see below | no |
| Presentation buffer (playout alignment) | yes | **recorded, not yet observed** — see below | no |
| Event → overlay state | yes | **82–234ms (dev) / 57.6–75ms (CI)** — a bracket for this leg + overlay composite+render together (250ms of the 800ms budget); the other four legs are unmeasured together or not serial with this pair per ADR-0129 — see below | no |
| Overlay composite + render | yes | yes | no |
| Headroom | n/a — arithmetic remainder | n/a | n/a |

**Camera → SFU has never been measured** (ADR-0197). This row said
"yes (SFU metrics)" on the strength of two tests that read no timing
figure. The pinned MediaMTX publishes no time-dimensioned family per path:
its jitter gauges belong to server-side sessions and stay at zero while it
pulls a source, which is how every camera here is ingested. It measures
ingest by volume. Tests fail when ingest stops, so the leg is *watched, not
measured*; measuring it needs another instrument.

**No leg is unbuilt any more** (spec 045). The presentation buffer was the
last, and #1714's premise — *"three of six legs are unbuilt"* — is now
spent: two were never unbuilt (spec 040 found the record wrong), and this
one has been built.

**That is not the same as the 800 ms path holding end to end.** Every leg
existing is a precondition for measuring the whole path, not a
measurement of it. #1714 stays open until someone has watched a wall and
re-measured the path with alignment active, and **inter-display
synchronisation remains unbuilt and out of scope** (ADR-0128) — it is not
a row here, and its absence is not covered by this paragraph.

**Spec 056 changed no cell of the table above, and that is the finding**
(ADR-0138). It built the first automated check that a tile carries an
overlay label over *decoding* video — the product's central behaviour,
previously unchecked in either direction, because every overlay fixture
pointed its camera at an address nothing serves. What it did **not**
produce is a figure: the value never reached the already-open tile, so no
iteration completed. Decode is now *observed*; observation is not a
latency figure, and the Measured column is about figures.

**That failure sits on the *event → overlay state* row**, which this table
already records as *recorded, not yet readable*. It is now also suspected
broken for an already-open tile — the state a fab wall is in permanently.
The row is unchanged because nothing was measured, but the suspicion
belongs beside it rather than only in a spec folder.

That feature's own task list predicted two legs would change state. They
did not, and the table says so rather than the prediction. A cell that
gains a *measured* because a plan expected one is the same defect as a
leg recorded unbuilt after it was built — arriving by a tidier route.

**It also spends the last §VII exemption, and that is now urgent rather
than theoretical.** ADR-0117 exempts a leg by its being *not yet
subject*; no leg is unbuilt, so **every leg is now subject** — and the
Dashboard column reads `no` for all five. Whether that column is
satisfied by a figure being readable in the sink, or demands a
purpose-built view, is **#1940, and it is not settled here**. Spec 045
does not resolve it and must not be read as having done so; it has
removed the last row that did not depend on the answer.

Keep this table current: a leg left recorded as unbuilt after it is built
would exempt itself from §VII by clerical error. **The reverse now costs
as much**: a leg recorded as measured before anyone has read its figure
claims a discharge nobody earned.

**That sentence describes something that happened** (spec 040). Two legs
above stood at "no" and "partly" while their code ran on every kiosk, and
so carried no §VII obligation for as long as the record was wrong. The
kiosk's `CellPage` renders `CameraViewer` — a **shared** composite that
owns the `<video>` element, drives the peer connection, and draws the
overlay onto the live frame. The claim came from a search scoped to
`apps/kiosk-web`, where the capability is not; it lives in `apps/shared`.
Four documents agreed with each other and none had been checked against
the code. The warning stays because it was right, and it can now point at
an instance.

**"In part"** (spec 040), defined as deliberately as "recorded, not yet
readable" below it: the decode budget spans *SFU sends → kiosk has
decoded*, and a browser cannot see the sending end without a clock shared
with the SFU. So what is recorded is `receive_to_decoded` — first packet
of a frame received through to that frame decoded — under a name that
does not claim the leg, and with **no budget attached**, because the
recorded fragment is the cheaper half and reporting it against 120 ms
would look like the budget passing. The leg is measured in part; the
column says so rather than rounding up.

**Its stated reason has changed, and the verdict has not** (spec 045,
FR-011). That paragraph used to end *"establishing one is the
presentation-buffer leg, which is not built"* — and that leg is now
built. A shared clock **does** exist: every tile of a wall is served by
one SFU, whose RTCP sender reports carry one clock (ADR-0128).

**It still does not close this leg.** Chromium exposes no per-frame
send-to-arrival mapping, so `SFU sends → decoded` can only be
*estimated* — round-trip time halved, plus buffer, plus decode — and an
estimate is not a measurement. Raising the column on that basis would be
the rounding up this table forbids everywhere else. So the entry stays
**in part**, now for a reason about what a browser exposes rather than
about a leg that did not exist.

**"Recorded, not yet observed"** (spec 045): the presentation-buffer leg
emits `kiosk-presentation-buffer` per tile, as a whole leg against its
200 ms budget — the kiosk both causes the delay and observes it, so
nothing is missing from the figure. Its skew rides a **separate**
instrument, because a spread between two tiles is not a duration any
frame spent travelling.

**Distinct from "not yet readable" below it, and weaker.** That entry
means the number cannot be reached from outside its process. This one
can be — it reaches the sink by the same path as the other kiosk legs —
but **no person has yet read it off a running wall**. The code is tested;
the wall is not. It becomes *yes* when spec 045's T026 is walked and a
figure is recorded, and not before: a leg marked measured on the strength
of a passing unit test is a §VII discharge nobody earned.

**The event → overlay bracket is recorded, and its scope is stated
explicitly** (ADR-0176, #1714, #1940). #1940 resolved in favour of
readable-in-the-dev-sink discharging §VII's obligation, which cleared
spec 108's measurement to be written here. **This is not the 800ms SLO
verified end to end** — the bracket covers this leg plus overlay
composite + render together, 250ms of the 800ms budget; the other four
legs remain unmeasured as a single continuous path, and per ADR-0129
the two halves are not even strictly serial any more. A leg recorded as
the whole SLO when it is a fraction of it is the same defect as a leg
recorded measured before anyone read its figure.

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

GitHub Project board mirrors specs and tasks as issues. Every commit and
PR references the relevant spec or task ID. Specs live in `specs/`; ADRs
live in `docs/adr/`.

### VI. .NET Aspire Is the Composition Root (ADR-024)

All runtime resources — services, Postgres, RabbitMQ, Keycloak, the
object store, Mosquitto, MediaMTX, the React apps — are declared in the
`AppHost` project using `Aspire.Hosting.*` integrations.

**Prometheus was listed here and is not declared** (ADR-0130). ADR-0118
abandoned the Grafana/Prometheus stack and chose the Aspire dashboard as
the single sink; this list never followed.

- **Dev:** `aspire run` starts the full stack.
- **Prod:** **one deployment per installation, serving one or more fabs**
  (ADR-0159) — one AppHost composition, one Keycloak realm, one instance of
  each service (ADR-0153). The intended path is `aspire publish --target k8s`
  generating Helm charts for k3s (ADR-025); **it has never been run** —
  `deploy/helm/` holds one hand-written Mosquitto chart (ADR-0130, issue 1015).
- **"Per fab" in this constitution never means the deployment.** A fab is a
  **data scope** — every fab-scoped record carries one, and access follows
  the caller's fab groups, of which a principal may hold several (ADR-0114,
  ADR-0145). Where a constraint is bound to the cameras' location — the OT
  VLAN, the PTP grandmaster — "per fab" means **per site**, and is unchanged.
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
  and the obligation attaches to whichever spec builds it (ADR-0117).
  The state of each leg is recorded beside the budget in §IV, so
  "not yet subject" is a claim someone made rather than an absence.
- **There is no dual-sink comparison phase** (ADR-0118). ADR-026 planned
  one; it never started, and none of the Grafana stack was built. A
  comparison needs two options and only one exists, so the choice is made
  by environment instead. Grafana remains the expected production sink,
  uncommitted until there is something to run it against.

### VIII. Safe by Default at Trust Boundaries

- **External events.** Rejected deliveries are **dead-lettered**, captured
  with payload and error, audit-only and never fanned out. A fab-scoped
  event-type registry now exists (spec 143, the first third of issue
  1972) — an operator can declare, list and retire the event types a fab
  expects. A per-`(fab, Source)` admission mode exists too (spec 269),
  with three states since spec 317 (issue 2325): an **undeclared** pair
  is open — an event of an unregistered type is stored and fanned out
  as it always was; a pair declared **`discovery`** holds such an event
  in the dead-letter table, reason `UnknownEventType`, audit-only and
  never fanned out; a pair declared **`strict`** refuses it at the door.
  Registering a type promotes that fab's held rows of it. The undeclared
  state is a deliberate departure from decision 018's two flags (user
  decision, 2026-10-08, on #2325), so that no deployment changed
  behaviour when quarantine shipped. Schema validation of known types
  (issue 2326) does not exist.
- **Kiosks.** Device-bound credentials **exist** — `POST /kiosks/enroll`
  mints a per-kiosk confidential client with a service account and a
  secret revealed **once per idempotency key** (ADR-0142): exactly once
  for a request that carries no `Idempotency-Key`, which is every request
  today, and once more only to a caller replaying its own key after a
  transparent retry. **The kiosk app does not use them**: it signs in
  as the shared public client through the authorization-code flow, with
  view-only scopes (ADR-008, ADR-0130, issue 1976). Kiosk-bound operator
  elevation is not built, and PTZ is not built, so that constraint has
  nothing to bind.
- **Cameras** are reached only by the SFU; no other service opens a
  connection to one, and that much is enforced in code. **The OT VLAN
  split and the dual-NIC bridge are deployment properties this repository
  cannot verify**, and *StreamKeeper* does not exist as a component
  (ADR-013, ADR-0130).
- **Authorization** is enforced by scope checks at every endpoint, plus
  fab-group membership. **`IAuthorizationDecisionPoint` does not exist**,
  so v2 cannot plug in a policy engine without touching call sites — the
  §IX obligation this bullet assumed is unmet (ADR-023, ADR-0130, issue
  1970).

### IX. Forward-Compatible Strategy Interfaces

For features explicitly scoped for evolution, define a strategy
interface in v1 so v2 can land without breaking changes.

| Feature | v1 implementation | Strategy interface | v2 candidate |
|---|---|---|---|
| Rule engine | Declarative + **AEL** (ADR-020, ADR-0130) | **`IRuleEngine`** (spec 110, ADR-0178) | Visual workflow (n8n / Node-RED) |
| Authorization | **Scopes + fab groups** (ADR-023, ADR-0130) | **`IAuthorizationDecisionPoint`** wraps the fab guard; the scope policy routes through it; the fab guard's call sites, the WHEP hook, webhook delivery and the audit post-query check do not yet (ADR-0183, issue 2225) | ABAC via OPA / Cedar |
| Camera adapter | **RTSP only** — ONVIF deferred (ADR-005, ADR-0178) | **Absent** (issue 1973) | Vendor SDKs (Axis VAPIX, Hikvision, …) |
| Observability sink | **Aspire dashboard** (ADR-0118) | n/a — one sink by decision | Production sink, deferred |

**Three of these four rows were stale, and the audit that found them is
ADR-0130.** The section's purpose is that v2 lands without breaking
changes — and **two of the interfaces it mandates "in v1" do not exist**,
while a third depends on an adapter seam that does not either. A column
for the interface has been added, because listing only the v1 and v2
implementations let the obligation this section exists to impose go
unrecorded for as long as nobody looked. Since then the rule engine and
the authorization interfaces exist; the camera adapter seam still does not.

---

## Technology Stack (Locked)

### Streaming

- **Protocol:** WebRTC end-to-end (ADR-004), StreamKeeper acts as SFU.
- **Codec strategy:** RTP passthrough where camera output is
  WebRTC-compatible; GPU transcode (NVENC / Quick Sync) only when
  forced. Sizing: ~1 NVENC-class GPU per 50–100 transcodes (ADR-011).
- **Scaling:** Horizontal shard-by-camera. Coordinator owns the
  cam→SFU map. Failover ≤ 5 s (ADR-012).
- **Camera protocols:** RTSP. ONVIF is deferred until a customer needs
  discovery (ADR-005, ADR-0178); its two security questions (who may touch
  the camera network, how a probe is attributed to a fab) are unanswered
  and need their own ADR first.
- **Time sync:** PTP (IEEE 1588) grandmaster per fab (ADR-014). NTP is
  fallback only and triggers `time_uncertain` flags. **This stands**, for
  fab-wide correlation and for inter-display sync — ADR-0128 amended
  ADR-014 only in that the *presentation-buffer leg* does not depend on
  PTP, not that PTP is dropped.

### Backend

- **.NET 11**, ASP.NET Core, **.NET Aspire** (ADR-024).
- **PostgreSQL** as default persistence (ADR-009). **TimescaleDB**
  (PostgreSQL extension) is permitted in time-series-shaped contexts;
  current use is AuditObservability per ADR-0101. **S3** for object
  storage, with VersityGW as the store that is tested against (ADR-0213);
  the operator of a deployment supplies the store (ADR-0207). The event
  archive uses it. **Decided, not built** for the audit archive, which is
  still written to Azure Blob Storage (Azurite emulator in dev/CI,
  ADR-0155). Snapshots and recording remain future uses.
  **Marten** remains permitted for event-sourced contexts and **is not
  used anywhere** — no context has yet justified it (ADR-0130).
  **Metrics go to the sink ADR-0118 chose**, not to Prometheus.
- **RabbitMQ** for both internal and external messaging (ADR-010).
- **Keycloak** for identity (ADR-007), federated to customer SSO when
  required.

### Frontend

- **React** + **TypeScript**, **Vite** dev server, registered as an
  Aspire JS resource. Browser-only — no native client. Target browsers:
  evergreen Chromium-based (Chrome, Edge). Required: WebRTC with
  `RTCRtpReceiver.jitterBufferTarget`, and `getStats` reporting
  `inbound-rtp` jitter-buffer and processing counters (ADR-0128).
  **Not** PTP-aware time APIs — no browser exposes any, and that
  requirement stood here unsatisfiable from ratification until 2026-08-28.

### Operations

- **k3s + Helm** in production (ADR-025). Pilot also uses k3s
  (single-node if needed) to keep one toolchain.
- **Argo CD / Flux** for v2 cloud-pushed releases per deployment
  (ADR-0159; originally *per fab*).
- **GitOps:** every deployment has its own deployment branch / values file
  (ADR-0159; originally *every fab*).

---

## Non-Functional Requirements

### Scale

- Pilot: 20 concurrent cameras.
- Production target: 250 concurrent cameras **per deployment**, shared by
  the fabs it serves (ADR-0159; originally *per fab*).
- Recording / replay: **out of scope for v1**, but architecture must
  not preclude it (an object store is provisioned; presentation timestamps
  are persisted).

### Availability

- 24/7 operation. Rolling updates are zero-downtime.
- StreamKeeper failover ≤ 5 s.
- **One instance per service** (ADR-0153). No service runs more than one
  replica, because at least five of nine contexts hold per-instance state a
  second replica corrupts — LayoutComposition's in-process SignalR groups over
  competing-consumer queues, Automation's rule cache, SystemVariables' reverse
  index, EventIngestion's MQTT client id (which hard-blocks rather than
  degrades), and StreamDistribution's health clock and startup mutators. A
  service earns a second instance by enumerating and resolving that state and
  by a test that **runs two instances and fails without the fix** — no lane
  runs two replicas today, so nothing else can verify such a fix.

  `api-gateway` is the one exception and a known-broken one: it runs at two
  replicas with an in-process rate limiter and no shared store (#2283).

  **The zero-downtime clause above is an aspiration, not a discharged
  requirement**, and ADR-0153 records why rather than deleting it: no
  deployment artefact exists — no Deployment, Service, Ingress, chart or
  Kubernetes publisher anywhere — so nothing can perform a rolling update for
  any service, and `/health` cannot return unhealthy (ADR-0154, #2125), so even with one
  the overlap window would be governed by timers rather than readiness. Pinning
  to one instance is the current deliberate position, not an oversight.
- A wall of 20 kiosks rebooting must come up unattended. **Not discharged: the
  mechanism exists** (specs 051 and 052; ADR-0133, ADR-0134), **and the
  target's own terms have never been exercised.** Spec 050 gave
  screens a wall-display account holding a grant that outlives the
  session, and review found the configuration unshippable: the realm file
  did not import at all, and the scope arrangement locked every operator
  out of the kiosk app. See ADR-0132, which is kept and corrected.

  **What ADR-0131 did leave standing**, and still holds: a screen returns
  from a restart while the session behind its stored grant lives — 30
  minutes idle, 10 hours regardless. An outage that outlasts the session
  still needs a person, and a continuously-running screen on a
  session-bound grant still drops out at the ten-hour ceiling, two to
  three times a day per screen (ADR-0198).

  **What spec 052 added.** A wall display now signs in as an account of
  its own, holding a grant that outlives the session ceiling — so the
  twice-a-day drop-out is gone for a screen configured as a wall
  (ADR-0134). Its authority is narrowed by construction rather than by
  assertion: a wall display uses its own client, which carries the read
  scopes and no write scope, so the longest-lived credential in the
  system is also the least able to change anything.

  **The containment landed before the widening, and that ordering is the
  point.** The provider grants every account created after import a
  privilege that mints credentials which never expire, so spec 050's
  claim — only wall displays hold it — was true of the realm file and
  false of every running system, including every kiosk ever enrolled.
  That privilege is now taken back as each account is created, using
  authority the identity service already held, and every check on it asks
  the running provider rather than reading the file.

  **What it does not cover, priced rather than hidden.** An account
  created by hand in the provider's console still inherits the privilege.
  Closing that needs realm-management authority — broader than the
  privilege it would contain — for a case the system does not drive, so
  it is filed (issue 1995) and the requirement was narrowed in the open.

  **What spec 051 added, and what it deliberately does not claim.**
  A wall now survives an *identity-service* outage without anybody
  walking to it: the provider was stopped and restarted with nothing
  touched, and the wall came back in about 34 seconds (ADR-0133). Before,
  it was still dark 90 seconds after the provider was healthy, because
  that failure had no retry in it at all. A screen the provider *refuses*
  now says so instead of rendering the provider's login form — a username
  and password prompt on a factory wall — and shows no credential field
  at all.

  **The target is still not discharged, and the reason has changed.**
  Both named failures are now addressed — an identity outage (spec 051)
  and the session ceiling (spec 052). What remains unmeasured is the
  target's own terms: **twenty screens have never been exercised** (four
  is the most, once), and **a real power cut has never been tested at
  all**. A reload is not a power cut, and four screens are not twenty.
  Until someone watches a wall of twenty come back from a real outage,
  this stays unmet — not because a mechanism is missing, but because
  nobody has looked.

  **Three claims made here were wrong and are corrected.** A wall-display
  grant would **not** have been view-only: the kiosk client already
  carries `sse.events.write`, so such a screen could inject events into
  its fab. Such a grant would **not** have been eternal: an unused
  offline session is removed after 30 days, which bounds the exposure and
  equally means a screen off for longer needs a person. And the privilege
  would **not** have reached wall displays alone — the provider's default
  role composite includes it, so every account created after import
  inherits it, including the service account of every kiosk enrolled at
  runtime. That last one is the claim this feature was refused over in
  spec 049, and the realm file cannot fix it: a narrowed composite is
  discarded on import, so it needs a step afterwards. All three were
  checked against a booted realm.

  **Every session figure quoted here is a provider default this
  repository does not set.** The realm file sets `accessTokenLifespan`,
  a shorter `access.token.lifespan` for `management-web` and `kiosk-web`
  (ADR-0198), and nothing else — the 30 minutes, the 10 hours and the 30
  days are all unstated. One relation is guarded: a test on the running
  provider fails when those two clients no longer renew inside the idle
  window. Otherwise the target, the problem and the exposure can move
  under a provider upgrade with every test still green.

  **The device-bound credentials this target once assumed are still not
  the answer.** They exist (`POST /kiosks/enroll`) and **cannot be used
  from a browser** — a page has no secure store, and a secret shipped to
  it is published. They remain minted and unconsumed (issue 1988), and the
  only design that could use them needs a device runtime (issue 1987).

### Security

- Cameras on isolated OT VLAN; StreamKeeper is the only bridge.
- Token-bound, short-lived credentials. No long-lived secrets in
  browsers.
- All inbound external events schema-validated at the boundary.
- All admin and config writes appear in the audit log.

### Data Retention (default; customer-overridable)

- Audit log: **365 days** hot in Postgres, then archived to the object store.
- Event log (ingested): **90 days** hot in Postgres, then archived.
- Metrics: retention is **whatever the chosen sink provides** (ADR-0118);
  in dev and CI that is the Aspire dashboard's in-memory window, which is
  not a retention policy. **The former "30 days in Prometheus, long-term
  in Thanos/Mimir" described a stack that was never built** (ADR-0130), and
  a real policy is owed once there is a production sink.
- Variable-change history: **180 days** in Postgres.

---

## Development Workflow

### Repository (ADR-027)

Single monorepo. Single `SmartSentinelEye.sln`. Per-context folders use
the Clean Architecture split (`Domain` / `Application` /
`Infrastructure` / `Api`).

```
smart-sentinel-eye/
├── src/                     bounded contexts + shared + AppHost
├── apps/web/                React frontend (Aspire JS resource)
├── tests/                   unit, integration, arch tests
├── deploy/helm/             generated by aspire publish
├── specs/                   Spec-Kit specs per feature
├── docs/adr/                ADRs promoted from this constitution
└── .specify/                Spec-Kit machinery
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

  These are two obligations, not one rule with an exception. Until
  2026-09-02 this read "Domain logic: TDD red-green-refactor" — which
  bound one layer, and which no behaviour-preserving change could
  satisfy at all. Quoting an observed failure is the only honest proof
  available: nothing in CI can establish after the fact that a test was
  written before the code.
- **Integration:** against real Postgres + RabbitMQ + Keycloak via the
  Aspire AppHost in test mode (the `AspireFixture`); no Testcontainers —
  CI runs the same fixture (Docker required on the runner). See ADR-0103.
- **Architecture:** `NetArchTest` rules enforce bounded-context
  boundaries. A failing arch test blocks merge.
- **Latency:** synthetic load tests covering the 250-camera target.
- **Waiting:** a test waits for a *condition*, never for a *count*. A fixed
  number of event-loop yields is not a bound on work that advances in
  another phase of the loop, so a settle of N yields followed by a
  synchronous assertion is a defect rather than a synchronisation
  primitive — it passes on the author's machine and fails under CI
  contention. Poll the condition against a wall-clock deadline; the
  deadline is a failure bound, not a wait (ADR-0150).

### Code Review and Merging

- Every PR has a linked spec or task (Spec-Kit ID or GitHub issue).
- PRs touching the event-to-overlay path must cite the latency budget
  legs they affect.
- `ultrareview` runs on PRs that touch security boundaries (Identity,
  Event Ingestion, StreamKeeper).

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

**Version:** 1.17.0 | **Ratified:** 2026-05-25 | **Last Amended:** 2026-12-30

**Amendment history.**
1.17.0 — **the archive speaks S3** (ADR-0213, issue 3799; 2026-12-30). The
technology stack named Azure Blob Storage, and it stays in use until the change is
built. Three places that still named MinIO now say *object store*. No principle
changes.
1.16.0 — **the backend runs on .NET 11** (ADR-0209; 2026-12-29). The technology
stack said .NET 10. No principle changes.
1.15.0 — **the rule engine seam exists** (ADR-0178, issue 1970; 2026-12-26).
§IX's *Rule engine* row stops recording `IRuleEngine` as absent: the live
event path and the rule dry run both decide through it. ADR-020's engine tag on
rule definitions is not built.
1.14.0 — **a session-bound screen drops out at the ten-hour ceiling**
(ADR-0198, issues 3391, 3455; 2026-12-26). §Availability said "about twice a
day" while the realm's lifetimes made it hourly: every automatic renewal met an
expired refresh token. The two browser clients now renew inside the idle window,
and the sentence on what the realm file sets names their shorter lifetime.
1.13.0 — **Camera → SFU is not measured** (ADR-0197, issues 2249, 2875). §IV's
row said "yes (SFU metrics)"; the SFU publishes no timing for this leg. The
budget and the obligation are unchanged.
1.12.0 — **the authorization decision point exists** (ADR-0183, issue 2225).
§IX's *Authorization* row stops recording `IAuthorizationDecisionPoint` as
absent: it wraps the fab guard and the scope policy routes through it. The fab
guard's call sites, the WHEP hook, webhook delivery and the audit post-query
check do not yet, and the row says so. §Security's *Authorization* bullet and
decision row 023 still state that the interface does not exist; ADR-0183 leaves
those two edits to a human.
1.11.0 — **the audit's residue is closed by ruling** (ADR-0178, issues 1969,
1973, 1976). §Stack's *Camera protocols* bullet and §IX's *Camera adapter* row
stop recording ONVIF as absent from a "day one" promise: it is deferred until a
customer needs discovery, and discovery's two security questions need their own
ADR first. The camera-adapter strategy interface stays **Absent (issue 1973)** —
ADR-0178 deliberately does not decide that seam. §Availability's
unattended-restart bullet stops opening with spec 050's withdrawal, which specs
051 and 052 overtook: the mechanism exists, and the target's own terms (twenty
screens, a real power cut) have never been exercised, so it remains undischarged.
The §IX *Rule engine* row is unchanged; ADR-0178 has it updated in the same PR
that lands `IRuleEngine`.
1.10.0 — **§IV records the #1714 bracket, scoped explicitly as partial**
(ADR-0176, #1714, #1940). The "event → overlay state" row's Measured
column changes from "recorded, not yet readable" to the actual figure
(82–234ms dev / 57.6–75ms CI), stated inline as covering only this leg
plus overlay composite + render together — 250ms of the 800ms budget —
not the SLO verified end to end. Cleared by ADR-0117's addendum
resolving #1940 in favour of readable-in-the-dev-sink discharging §VII.
1.9.0 — **"per fab" stops meaning the deployment** (ADR-0159, issue 2080).
§I, §VI and §Operations described one installation per fab, which makes a
principal holding two fabs impossible — yet the realm holds one realm with
four fab groups, spec 008 chose a single shared realm for v1, and specs
013–019 build fab scoping for exactly that principal. The maintainer confirmed
multi-fab on 2026-09-04 (issue 2069). A deployment now serves one or more fabs;
a fab is a data scope; site-bound constraints (VLAN, PTP) are unchanged. A
deployment may span sites: §I's self-containment now admits the operator's
own inter-site WAN, and §IV records that the camera → SFU leg assumes a
site-local camera. §Scale's 250 cameras are per deployment, not per fab.
§VI's Prod bullet also stops implying the Helm path runs: it never has
(issue 1015).
1.8.0 — the kiosk bullet's *single-reveal secret* becomes *revealed once
per idempotency key* (ADR-0142). A transparent retry is indistinguishable
from the original request by construction, so a secret that may never
cross the wire twice cannot coexist with a retrying client; the caller
otherwise receives a 409 for a device it created and can neither use nor
re-register. Unchanged for every request that carries no key, which is
all of them today.
1.7.0 — §II's banned set becomes a **category** rather than an
enumeration (ADR-0140). The nine-type list 1.6.x introduced had a hole on
the day it was written: it banned `int` and `long` and omitted `short`,
so `AuditEvent.SchemaVersion` was a bare numeric primitive on a domain
model, legal by clerical accident. Any type with a C# keyword spelling is
now banned by *being* one, plus a short named list of BCL types. §II also
gains an explicit **scope** — the ban binds state, not computed answers
like a `bool` predicate or `CompareTo` — and the backing-value exemption
becomes **plural**, since the singular wording both excluded composite
value objects and stretched far enough to excuse `Tile.Row`/`Tile.Col`,
which were not backing values at all.
1.6.0 — §IV withdraws the SLO's **frame-synced** claim (ADR-0129,
issue 1967). The overlay is a label layered over the video, not paired with
the frame whose instant it describes — which needs a clock shared between
camera and event source, i.e. PTP hardware this system does not have. A
label is **aged** to match its picture instead. §IV now also records **which
way playout buffering moves the gap**, because spec 045 widened it by adding
buffer and only a code reading noticed.
1.5.0 — the founding decisions audited against the code (ADR-0130,
issue 1969). §IX gains a **strategy interface** column and three of its
four rows are corrected: the rule engine runs AEL not CEL, authorization
is by scopes and fab groups not four named roles, the camera adapter has
RTSP but no ONVIF, and the observability row still described the
dual-sink stack ADR-0118 abandoned. **Two interfaces §IX mandates "in
v1" do not exist** (issue 1970). §VI's resource list named Prometheus,
which the AppHost does not declare; §Stack claimed Prometheus for
metrics and overstated Marten; §Retention promised 30 days in Prometheus
with Thanos or Mimir, none of which exist. Of 89 audited claims, 52 hold.
1.4.0 — §IV's leg table: the presentation buffer moves from unbuilt to
implemented and **recorded, not yet observed**, a fourth state defined
beside the existing three — the figure reaches the sink but no person has
read it off a running wall, and it becomes *yes* only when spec 045's
T026 is walked. No leg is unbuilt any more, which is not the same as the
800 ms path holding end to end. The decode leg stays **in part**: its
stated reason (that no shared clock existed) is now wrong, but Chromium
exposes no per-frame send-to-arrival mapping, so the leg can only be
estimated and an estimate is not a measurement (spec 045, #1714).
1.3.0 — the presentation-buffer leg is renamed from *(PTP)* to *(playout
alignment)* in §III and both §IV tables, and §Frontend's "PTP-aware time
APIs required" is replaced with the WebRTC capabilities a kiosk actually
needs — no browser exposes a PTP time API, so that requirement had been
unsatisfiable since ratification. PTP itself is unchanged for fab-wide
time and inter-display sync (ADR-0128, #1714). **The leg's Implemented
column is deliberately untouched: renaming a leg is not building it.**
1.2.0 — §VII's sink bullets rewritten: one sink per environment, and the
dual-sink comparison phase abandoned because it never started (ADR-0118,
#1707).
1.1.0 — §VII's dashboard requirement narrowed to implemented legs, with a
leg-state table added to §IV (ADR-0117, #1681).
