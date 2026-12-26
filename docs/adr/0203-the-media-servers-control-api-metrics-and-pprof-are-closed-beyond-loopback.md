# ADR-0203: The media server's control API, metrics and pprof are closed beyond loopback

**Status:** **Accepted** by the owner on 2026-12-27, on #3653.
**Date:** 2026-12-26
**Extends:** ADR-0171 (its deployment requirement names port 9997 only)
**Relates to:** ADR-0106, ADR-0130, ADR-0177, decision rows 013 and 025, issues 1015, 2092, 2282 and 2659

## Context

Issue 2282 reported that MediaMTX's control API, metrics and pprof all skip the auth hook. Part of that is settled:
**ADR-0171 put the control API behind the hook** on 2026-10-11, after the issue was written. What stands today:

| Port | State in `mediamtx.yml` | Who calls it | Credential |
|---|---|---|---|
| 9997, API | on, behind the hook | StreamDistribution's gateway | shared secret as Basic auth |
| 9998, metrics | on, excluded from the hook | the AppHost readiness check and `SfuIngestMetricsTests` | none |
| 9999, pprof | off, excluded from the hook | nobody | none |

`MediaMtxControlApiAuthIntegrationTests` holds the first row against the running server. No AppHost endpoint of
MediaMTX is marked external, and no deployment manifest for it exists. Three gaps are left:

- **Metrics have no network rule.** ADR-0171 leaves them open and says its network requirement covers them, but that
  requirement names only 9997. They carry more than the path names ADR-0171 lists: in 1.21.0 each WebRTC session
  comes with the viewer's address (`remoteAddr`).
- **The pprof exclusion does the opposite of its comment.** `mediamtx.yml` says a future `pprof: yes` would fail
  closed through the hook. In the 1.21.0 source an excluded action is admitted before the hook is asked, so pprof
  would be open to anyone who reaches the port.
- **All ports listen on every interface.** The SFU is the bridge between the camera network and the IT network
  (row 013), so without a rule both sides reach them.

## Decision

**Keep ADR-0171's hook for the API, close the rest by network rule, and let pprof fail closed.** Beyond loopback:

1. **9997 is reachable from StreamDistribution only**, and still needs the secret. The network rule and the secret
   are both required; neither replaces the other. The secret is the deployment's own, never the development default.
2. **9998 is reachable from the readiness probe and the metrics collector only.** It stays excluded from the hook.
   No collector exists today, so today that means the probe.
3. **pprof stays off, and its exclusion is removed.** If someone turns it on, the hook refuses it.
4. **None of the three is ever routed by the Ingress or the gateway.** Issue 1015 therefore does not carry this rule.
   It ships **in the same change as the first SFU manifest**, as a default-deny rule that lists what is allowed.
5. If the SFU runs with `hostNetwork`, where ADR-0171 found NetworkPolicy unreliable, `apiAddress` and
   `metricsAddress` bind to an internal address and the host firewall holds the rule.

## Consequences

- **Positive:** the first manifest has a rule to follow instead of a development file to copy.
- **Positive:** turning pprof on for a diagnosis no longer opens it by accident.
- **Negative:** the first SFU manifest cannot ship without its network rule and a check of it.
- **Negative:** metrics rest on one layer. A mistake in the network rule shows camera paths and viewer addresses. It
  does not allow a change to a stream.
- **Negative:** the secret travels as Basic auth over plain HTTP, to MediaMTX and on to the hook. Whether that link
  needs TLS is for the deployment spec, once it is known if the two services share a node.
- **Neutral:** development and tests should not notice. The metrics endpoint and its check stay, and nothing uses
  pprof. `camera-sim` keeps its open API: it exists only in the developer's run mode and must never be published.

## Alternatives considered

- **Network rule only, API out of the hook again.** Cheapest at run time: no round trip per API call. Rejected: it
  undoes ADR-0171, and one wrong rule would again let a caller repoint every camera.
- **Hook for everything.** One mechanism and no open port. Rejected: the hook refuses `metrics` today, so it would
  need a new branch and every scraper the secret. The readiness check would also break: it reads `/metrics` without
  a credential, and StreamDistribution, which serves the hook, waits for that check (ADR-0177).
- **`authInternalUsers` for the API, limited by address and permission.** Not available beside the hook: 1.21.0 uses
  one `authMethod` for all actions and reads the internal users only under `internal`. Switching would drop the
  hook's fab, offline and retired checks for viewers (ADR-0161, ADR-0199).
- **Bind the API and metrics to the container's loopback.** Rejected as the general rule: StreamDistribution and the
  development port mapping reach MediaMTX from outside its container.

## Implementation notes

Follow-up work, not part of this ADR. MediaMTX statements above come from the v1.21.0 source and default
configuration, not from a running server.

1. **Remove the pprof exclusion** and correct its comment, also in `MediaMtxAction` and its test. Red first: an
   architecture test that `mediamtx.yml` excludes nothing but `metrics` from the hook and does not turn pprof on.
   It fails today on the `pprof` entry. To verify: start MediaMTX once with `pprof: yes` and see 9999 answer 401.
2. **Pin the published composition:** no MediaMTX endpoint for 9997 or 9998 is external, and 9999 has none. This is
   true today, so the test is a characterisation, green from the start. `Publish.snapshot.txt` already records it;
   a named test says why.
3. **With the first SFU manifest:** the default-deny rule. Red first: a check on the cluster without the rule, where
   a foreign pod and a host on the camera network reach 9997 and 9998. With the rule both are refused, and
   StreamDistribution and the probe still get through. Rendering the manifest does not prove this.
4. **In the same manifest:** a deployment that does not set the API secret fails to start. Red first: publish
   without it. What the publisher writes for an unset secret has not been checked; it has never been run.
5. **On acceptance:** add "Extended by ADR-0203" to ADR-0171, and close issue 2282 once step 1 is merged.
