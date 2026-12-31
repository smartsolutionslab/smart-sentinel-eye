# Verification 540: The event archive speaks S3

**Phase**: 5 · **Task**: T012 · **Date**: 2026-12-31

## What was observed

The running `event-ingestion` service archived a month of 2024 and removed it, after its store had stopped in the middle
of a run. Observed on the booted stack of a CI machine (run 53050699155, all 11 tests that stop resources passed), not
on a developer's machine: there was too little disk space for the stack. The test
`EventRetentionThroughAnOutageTests` stays and runs every night.

| Time (UTC) | What happened |
|---|---|
| 22:51:41 | The service starts. Its run waits for the month, which the test has locked |
| 22:51:46 | The store is stopped, then the month is released |
| before 22:57:52 | An event sent to `POST /events/manual` is accepted and stored; the three old events are still in Postgres |
| 22:57:51 | The run ends with the message below |
| 22:57:52 | The store is started again, empty and without a bucket |
| 22:58:09 | The service is restarted |
| 22:58:14 | Both days archived, the month removed |

```
22:57:51.710 The event archive did not answer for fab t37999ac5a80d5's events of 2024-05. Nothing more is archived or removed until the next run.
22:58:13.923 Archived 2 event(s) of fab t37999ac5a80d5 from 2024-05-03.
22:58:13.975 Archived 1 event(s) of fab t37999ac5a80d5 from 2024-05-17.
22:58:14.211 Removal of fab t37999ac5a80d5's events of 2024-05 (3 event(s)): Removed.
```

Afterwards the audit trail held `EventMonthArchivedV1` for `fab=t37999ac5a80d5/year=2024/month=05`, and the store the
content and the completion record of both days.

**A silent store takes six minutes to be reported.** Connections to the stopped store were accepted and never answered,
so the service waited its two minutes three times. The first run of the test (53048983006) failed because it waited only
two minutes. Ingest is not affected meanwhile.

## A large day

270,000 events, 199 MiB compressed, against a store container of its own on a developer's machine, measured twice:

| | First | Second |
|---|---|---|
| Write | 7.6 s | 8.2 s |
| Read back | 1.2 s | 1.2 s |

Working set 154 MiB before, 188 MiB at its highest.

## Latency

N/A: the archive is not on the event-to-overlay path.

## Not covered

- A power cut, TLS, and a restore from a backup.
- The retry five minutes after an unfinished run was not awaited; the service was restarted instead. Unit tests cover it.
- Ingest was checked with one event during the outage, not under load.
