# ADR-0206: Every handler chain is built while the host starts

**Status:** **Accepted** by the owner on 2026-12-27, on #3675.
**Date:** 2026-12-27
**Supersedes:** —
**Superseded by:** —
**Amends:** —

## Context

Wolverine runs on its default `TypeLoadMode.Dynamic` (ADR-0042, ADR-0088). It
generates and compiles a handler chain the first time a message of that type is
handled, under one process-wide lock. The first build in a process includes the
C# compiler's cold start, and every message that needs any unbuilt chain waits
behind it.

Measured on the Aspire stack: 1.4–2.9 s for the first build, 17–264 ms for
later ones. A LayoutComposition archive queued behind that first build reached
the hub 1607 ms after the request (12 ms warm), against spec 003's 1 s
operator-action SLO. LayoutComposition then warmed its own two relay chains. All
other chains, including consumers on the constitution §IV event-to-overlay path,
were still built on first use after every deploy or pod restart.

## Decision

1. `AddWolverineForContext` registers one hosted service,
   `HandlerChainWarmUpHostedService`, which builds every handler chain Wolverine
   discovered in the process. It replaces the LayoutComposition relay warm-up.
2. **Start-up waits for it.** It runs in `StartAsync`, so the HTTP server, which
   starts after the hosted services, does not listen until the chains exist. No
   health check is added: ADR-0154 keeps readiness equal to liveness, and a
   background warm-up would need a gating check or leave the gap open.
3. **A failed build never stops the service.** It is logged as a warning naming
   the message type, the remaining chains are still built, and the failed one is
   built again on its first message, as before.

## Consequences

- The first message of a type no longer pays a build. Measured in one process
  with stubbed transports and no database, on a 4-core machine that was heavily
  loaded by other builds (load average 18–55), so read the figures as ranges, not
  as a benchmark:

  | Context | Chains built | Time to build all | First use without warm-up |
  |---|---|---|---|
  | AuditObservability (most chains) | 29 | 2.9–6.3 s | 1.7–2.4 s |
  | LayoutComposition | 26 | 2.6–4.6 s | 1.6–1.8 s |
  | EventIngestion | 19 | 2.5–2.7 s | not measured |

  A first `LayoutRevisionPublishedV2` took 1.5–1.7 s without the warm-up and
  25–32 ms with it.
- **Every service starts later by the time to build all its chains**, roughly
  3 s on the machine above. Services starting together compete for the compiler,
  so a cold deployment may see more. Any start-up or liveness probe must allow
  for it.
- A message already queued when a process starts can still meet the cold
  compiler: Wolverine's listeners start before the warm-up runs.
- Discovery mistakes become visible at every start. The conventional discovery
  picks up methods that are not message handlers: AuditObservability's
  `AuditingMessageHandler` yields a chain for `System.Type` that cannot be built,
  and it is warned about each time. Fixing discovery is separate work.
- The warm-up uses `HandlerGraph.Chains` and `HandlerGraph.HandlerFor`, public
  members of a runtime type. A Wolverine upgrade may change their behaviour; the
  warm-up tests observe Wolverine's own build log to catch that.
- ScenarioSimulator configures Wolverine itself and is not warmed. It is a
  dev-only host (ADR-0111).

## Alternatives Considered

- **Per-context warm-ups**, as LayoutComposition had. A context pays start-up
  time only for the chains it lists. Rejected: it is nine lists to maintain, and
  a handler missing from one is silent until its first message is slow.
- **`TypeLoadMode.Static` with pre-generated code (`codegen write`).** It removes
  the runtime compiler, so both the start-up cost and the first-use cost go.
  Rejected for now. It needs a code generation step that boots each of the nine
  hosts with its configuration, in the build or checked in; generated code that
  is stale or missing fails at start; and every handler change has to regenerate
  it. It was not tried or measured. Revisit if start-up time becomes a problem.
- **Warm up in the background.** Start-up stays short, but the service reports
  ready while the first messages still wait on the compiler's lock.

## Implementation Notes

No migration and no configuration. Related: ADR-0042, ADR-0088, ADR-0154.
