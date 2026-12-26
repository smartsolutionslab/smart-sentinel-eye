# ADR-0197: The camera → SFU leg is watched, not measured

**Status:** **Accepted** by the owner, who approved the change of record on 2026-10-21 and its writing on 2026-12-26 (issue 2249)
**Date:** 2026-12-26
**Amends:** constitution §IV (the leg table), version 1.13.0
**Relates to:** ADR-0117, spec 024, spec 125, issues 1714, 2192, 2249 and 2875

## Context

§IV's leg table recorded *Camera → SFU* (≤ 80 ms) as measured, "yes (SFU metrics)". Nobody had read such a
figure, because there is none. Spec 125 read the live metrics of the pinned MediaMTX (`1.21.0-ffmpeg`):

- none of the seven `paths_*` families is a time; all are volumes or counts;
- the four jitter gauges belong to server-side sessions, and an RTSP source pull is not a session, so they
  stay at zero for every camera here;
- the other timed families are for SRT, which is not used.

The two tests behind the claim matched the word `paths` and a 200 answer. Spec 125 replaced them with tests
that fail when ingest stops.

## Decision

The table records the leg as **not measured**. The budget of 80 ms and §VII's obligation stay as they are: the
leg is built, so it is subject to both, and the record now shows that neither is met.

## Consequences

- **Positive:** the table no longer claims a discharge nobody earned.
- **Negative:** one more leg of the 800 ms path is openly without a figure. Measuring it needs an instrument
  other than the SFU's metrics endpoint. That is a separate design question and is not answered here.

## Alternatives considered

- **Keep "yes" because ingest is observed.** Rejected: the column is about figures, and volume says nothing
  about delay.
- **Use the jitter gauges.** Rejected: they are structurally zero for a source pull, and jitter is not latency.
