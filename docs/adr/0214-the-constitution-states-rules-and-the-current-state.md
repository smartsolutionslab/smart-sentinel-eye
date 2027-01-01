# ADR-0214: The constitution states rules and the current state, not their history

**Status:** **Accepted** by the owner on 2027-01-01, on PR #3814
**Date:** 2027-01-01
**Amends:** the constitution, version 1.18.0
**Supersedes:** —
**Superseded by:** —

## Context

The constitution has grown to 800 lines and 44 KB. Most of the growth is narrative: what a
sentence used to say, who noticed, and which spec corrected it. About 130 lines are an
amendment history that repeats the ADRs.

Agents read this file in the Specify, Plan and review phases. A rule buried in its own
history is harder to find, and stale sentences survive in the narrative. Several
did: ADRs accepted later replaced them, and nobody edited the paragraph.

## Decision

1. **The constitution states rules, and where a rule is not met, the current state.** The
   reason for a rule is in the ADR it cites. Earlier wording is in git.
2. **An amendment gets one line** in the version table: version, change, ADR.
3. **No rule, budget, exemption or retention period changes with this ADR**, apart from the
   corrections listed below.
4. Section numbers and headings stay, because code, tests and ADRs cite them.

### Facts corrected

| Section | Said | Says now | Source |
|---|---|---|---|
| §I | Identifiers are ULIDs | Guid v7 | ADR-0039 |
| §III | Event Ingestion has an AMQP ingress and schema validation | REST, webhook and MQTT; validation is listed as missing in §VIII | code, issue 2326 |
| §III, §Streaming, §Availability, §Security, §Code Review | *StreamKeeper* is the SFU, with a pool and a coordinator | MediaMTX is the SFU; sharding is marked unbuilt | ADR-0130, issue 1974 |
| §IV | Whether a readable figure satisfies §VII is unsettled | It does | ADR-0117, addendum |
| §V | The board mirrors tasks as issues; every commit cites a spec or task | One issue per feature; every PR cites one | practice since spec 028, ADR-0085 |
| §VIII | `IAuthorizationDecisionPoint` does not exist | It exists and wraps the fab guard | ADR-0183, which prepared this edit |
| §VIII | Kiosks share one client with view-only scopes | `kiosk-wall` is read-only; `kiosk-web` also carries `sse.events.write` | ADR-0181, realm file |
| §Availability | The gateway runs two replicas and is known to be broken | One instance, like every service | ADR-0153, issue 2283 |
| §Availability | An account created by hand inherits the offline privilege | No account inherits it | ADR-0181 |
| §Availability | A device runtime is an open issue | Declined for now | ADR-0202 |
| §Repository | `SmartSentinelEye.sln`, `apps/web/`, generated Helm charts | `SmartSentinelEye.slnx`, `apps/`, hand-written charts | repository |

## Consequences

- **Positive:** the document is half as long, and each rule can be found.
- **Positive:** a stale fact has fewer places to hide.
- **Negative:** a reader who wants to know why a sentence changed has to open the ADR or
  `git log`. That is the intended place.
- **Negative:** whoever shortens a text can lose a nuance. The review of this change should
  compare §II, §IV and §Availability sentence by sentence.
- **Left open:** §Security forbids long-lived secrets in browsers, and the wall grant of
  ADR-0181 is one. The rule is unchanged here and the departure is now named beside it;
  whether it becomes an exemption is a decision of its own.
- **Left open:** the *Dashboard* column in §IV reads "no" for every leg, although a figure
  readable in the development sink now counts. Filling it needs someone to look at the sink.

## Alternatives Considered

- **Move the history into a separate file.** Rejected: it would be a third copy beside the
  ADRs and git, and nobody would maintain it.
- **Correct the facts and keep the narrative.** Rejected: the narrative is where the stale
  facts survived.

## Checklist

- [x] Does this change a locked decision? No. The agent briefs were checked against
  the corrected facts; their own corrections are in PR #3813 (ADR-0201).
