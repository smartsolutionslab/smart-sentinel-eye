# 539 — Two instances of one service, in a test

**Issue:** #2423 (standing record of ADR-0153's table) · **ADR:** 0153 clause 3, 0068 (Aspire fixture)

## Problem

ADR-0153 allows a service a second instance only once a test runs two instances and fails without the fix. No such
test can be written today, because nothing in the test suite can start a second instance. So no row of the table can
be worked on.

## Goal

- A test can start a second process of any service the stack runs, next to the first one, and stop it again.
- One test uses it, on the row the ADR explains in most detail: layout-composition tells a published layout only to
  the screens connected to the instance that took the message.

## Not in scope

- A fix for any row, a backplane, or a second instance in the AppHost. `AppHostReplicaCountTests` stays as it is.
- The other rows. They follow one at a time.

## Acceptance

1. With two instances running, both take part, and each of eight published layouts reaches the screens of exactly one.
2. After the test the second instance is gone, and the rest of the suite is green.
3. When the second instance does not start, the test says so with its last log lines.

## How it works

`SecondInstance` reads the command and the environment of the running resource from Aspire and starts them again with a
port of its own. A replica count in the AppHost was rejected: the whole suite would then run against two instances.

The test describes a limit, not a wish. Once layout-composition can run twice, it fails and is turned round: every
layout then has to reach the screens of both. Phase 4a is therefore characterisation (ADR-0144): no production code
changes.

## Tasks

- [x] T001 `SecondInstance` in the Aspire fixture folder
- [x] T002 `TwoLayoutCompositionInstancesIntegrationTests`, assigned to a CI shard
- [x] T003 Watched green in CI, twice: 379 of 379 tests in its shard, both times
