# Verification 541: The audit archive speaks S3

**Phase**: 5 and 6 · **Tasks**: T013 to T015 · **Date**: 2027-01-01

## What was observed

The running `audit-observability` service archived a chunk of August 2025 and dropped it, after its store had stopped in
the middle of a run. Observed on the booted stack of a CI machine (run 53075006382, all 12 tests that stop resources
passed), not on a developer's machine: there was too little disk space for the stack. The test
`AuditRetentionThroughAnOutageTests` stays and runs every night.

| Time (UTC) | What happened |
|---|---|
| 02:34:34 | A run waits for the chunk, which the test has locked. The store is stopped, then the chunk is released |
| 02:40:49 | The run ends with the message below |
| then | A camera is registered, and its audit row is recorded. The three old rows are still in Postgres, and nothing is announced |
| 02:40:50 | The store is started again |
| 02:40:51 | The chunk is archived, announced and dropped |

```
02:40:49.292 Retention sweep failed; the worker keeps running and retries within minutes.
             AuditArchiveUnreachableException: The audit archive did not answer.
02:40:51.736 Archived audit chunk ab13f279-… (3 rows) to fab=_unscoped/year=2025/month=08/chunk-ab13f279….ndjson.gz.
02:40:51.971 Dropped audit chunk ab13f279-… (_timescaledb_internal._hyper_1_2_chunk) from TimescaleDB.
```

Afterwards the store held the content with the three rows and its completion record. As for events, a silent store takes
about six minutes to be reported. The integration stack repeats a run after three seconds, a deployment after five
minutes.

The first run of the test (53072942012) failed before it began: the log of the service was not followed.

## Faults put in on purpose

Each was reverted after the named test had turned red.

| Fault | Test that failed |
|---|---|
| A fuller archive is overwritten | `An_archive_with_more_rows_than_the_chunk_stays_and_a_warning_names_both_numbers` |
| A run goes on without the lock | `While_another_process_archives_this_one_touches_nothing_and_comes_back_within_minutes` |
| A chunk that is kept is announced | `A_chunk_whose_archive_holds_more_is_kept_and_not_announced_and_the_others_go_on` |
| Damaged content counts as archived | `Content_of_another_length_than_recorded_is_written_again`, `Other_content_of_the_same_length_does_not_count` |

## Runbook

The commands for the buckets, the accounts, the policies, reading, listing, copying and deleting were run once against a
VersityGW 1.12.0 of their own. Each service got 404 in its own bucket and 403 in the other one. It could not delete, and
could not write outside `fab=…`. The SQL query was not run there.

## Findings of the reviews

| Finding | Outcome |
|---|---|
| A process that lost its database session could replace a newer archive after the chunk was dropped | Reproduced and fixed: the store replaces only the version that was compared. Holds for events as well |
| Giving back a lost lock hid how the run had ended | Fixed for audit rows. Events follow in a change of their own |
| `AWS_USE_FIPS_ENDPOINT` or `AWS_USE_DUALSTACK_ENDPOINT` in the environment stopped every request | Reproduced and fixed |
| The reader for events could also read the audit trail of all fabs | Fixed in the runbook: a reader per archive |
| A service account could overwrite what a person had set aside | Fixed in the runbook: it writes only below `fab=` |
| An upload accepted content after its completion | Fixed |
| Missing tests: refused record, content replaced right after the upload, record with another MD5 | Added |
| The runbook promised a retry within minutes for every failure | Corrected: a day, except when the store is silent |
| After a restore of an older database, equal numbers hide missing rows, and a damaged archive counts as none | **Accepted**, as planned. The runbook says to stop archiving before such a restore |
| No warning for an `http` address | **Accepted**: run mode uses it, and the runbook asks for `https` |

## Not shown

- A power cut, TLS, a restore from a backup, and another store than VersityGW (ADR-0213).
- A chunk of production size. The large day of spec 540 used the same upload code.
- A store that ignores `If-Match` and `If-None-Match`. The gap of the first finding stays open there.

**Latency:** N/A. No leg of the path from event to overlay is affected.
