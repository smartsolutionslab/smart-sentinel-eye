# ADR-0209: The backend runs on .NET 11

**Status:** **Accepted** by the owner on 2026-12-29, on #3741.
**Date:** 2026-12-29
**Supersedes:** —
**Superseded by:** —
**Amends:** constitution §Technology Stack (it said .NET 10); ADR-0154 (how a
transient database error reaches a readiness check)

## Context

The stack was locked to .NET 10. Since .NET 11 shipped, the Microsoft packages
this repository uses come as 11.x, and Dependabot offers them one group at a time
(#3713 to #3716). Taken alone, each would mix 11.x packages into a .NET 10 host.
Microsoft.Extensions.Http.Resilience and the ASP.NET Core and EF Core packages
belong to one release train and have to move together.

The owner decided the move on 2026-12-28.

## Decision

1. **Every project targets `net11.0`** and is built with the SDK `global.json`
   pins (11.0.101). There is no multi-targeting.
2. **ASP.NET Core, EF Core, Npgsql and the Microsoft.Extensions packages move
   together** to their 11.x releases.
3. **Wolverine stays on 6.x** in this step. Version 7 changes its own defaults
   and is a decision of its own.
4. **Behaviour stays the same** except where the platform changed underneath, and
   each such place is named below.

## Consequences

- **Camera addresses.** .NET 11's `Uri` refuses some bracketed IPv6 hosts .NET 10
  accepted: one with a prefix length (`[fe80::1/64]`), and a zone with punctuation
  other than `.`, `-`, `_` and `~`. Registering such an address is now refused. A
  stored one still loads, but it is shown as the placeholder for an unreadable
  address, and its stream cannot be registered again from it.
- **A password .NET 11 hides in the host is still refused.** It reads
  `rtsp://user:secret@.` as a host with no user info, so the rule against
  credentials in an address now also looks at the host.
- **Transient database errors** no longer arrive wrapped in
  `InvalidOperationException`: Npgsql's provider dropped its own execution
  strategy. ADR-0154 describes the wrapping; it is gone. A transient refusal with
  a SQLSTATE no longer escapes the outbox check: the check itself answers
  Degraded, still with status 200.
- **HTTP resilience logs one line per call at Information** since Polly 8.7. The
  service defaults put it back at Debug.
- **Generated SQL** loses redundant casts on converted columns. Predicates and
  index use are unchanged.
- **Every machine needs the .NET 11 SDK**: developers, CI, Codespaces and the
  cloud environment's setup script.
- **Support ends no earlier than before.** .NET 11 is a standard-term release,
  supported for two years; .NET 10 is a long-term one, supported for three and
  released a year earlier. Both end in November 2028. The next move is therefore
  to .NET 12, the next long-term release.
- Roslyn is pinned to 5.9.0, because Wolverine 6 asks for an older version than
  EF Core 11 needs. The pin goes when Wolverine asks for 5.9 or newer.

## Alternatives Considered

- **Stay on .NET 10 until .NET 12.** It is supported until the same month.
  Rejected by the owner: the 11.x packages would have to be held back for a year.
- **Move only the packages.** Rejected: it runs 11.x libraries on a 10.x
  framework, a combination nobody tests.
- **Move Wolverine to 7 as well.** Rejected here: two platform changes in one
  step could not be told apart when something breaks.

## Checklist

- [x] Agent briefs, CLAUDE.md, README and the constitution name .NET 11 (ADR-0201).
