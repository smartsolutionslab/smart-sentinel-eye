# Tasks 507: A 401 is not a verdict

**Spec:** [spec.md](spec.md) · **Plan:** [plan.md](plan.md) · **Issue:** #3302 (feature-level, on Project #13)
**Colour:** **red**. Every new-behaviour test is observed failing before its implementation (ADR-0139). The cases named *characterisation* are observed green before and after, and stay unmodified.
**Engineer:** `frontend-engineer` only. Single slice (US1). The change is one branch in one hook, and its consequences are what the tests pin.
**Follow-up, not in this slice:** #3331 deletes the wall-credential machinery this change makes unreachable (plan D3).

Format: `[ID] [P?] [Story] description: files`

## Phase 4a: tests first (test-writer). Observe red, quote verbatim

- [ ] T001 [P] [US1] **Shared hook, red.** Add or invert these cases in
      `apps/shared/src/ui/composites/CameraViewerRefusal.test.tsx`, using the existing harness (fake timers, `Math.random` → 0.5, `postCount`, `resilienceLines`):

      | Test name | Expected red today |
      |---|---|
      | *Reads Reconnecting… on a 401, with the fixed hint and not the server's body* (inverts *Reads Access refused on a 401 and makes no further POST after sixty seconds*) | `Unable to find an element with the text: Reconnecting…`, because the tile reads *Access refused* |
      | *Makes a second POST after the first backoff step when the first is answered 401* | `expected 1 to be 2` |
      | *Paces repeated 401s by the capped ladder: seven POSTs before sixty seconds* (POSTs at 0, 1, 3, 7, 15, 30 and 45 s with jitter pinned) | `expected 1 to be 7` |
      | *Keeps a retry answered 401 on the ladder and makes a third POST* (inverts *Ends the ladder in refusal when a retry is answered with 401, making no third POST*) | `expected 2 to be 3` |
      | *Goes Live on its own when a 401 is followed by an admitted offer, without a remount* | *Live* never appears; one POST |
      | *Presents the token current at the retry, not the one that was refused* (`getToken`: `stale`, then `renewed`) | the second POST is absent, so `Authorization` is `undefined`, not `Bearer renewed` |
      | *Retries a tile with no token at all, and presents a token once one exists* (inverts *Refuses a tile with no token at all, rather than retrying*) | `expected 1 to be 2` |
      | *Logs whep-unauthorized for each refused attempt and no whep-refused line on a 401* | `whep-refused` has length 1, `whep-unauthorized` has 0 |
      | *Reports nothing to its owner when the WHEP answer is 401* (inverts *Reports unauthorized once when the WHEP answer is 401*) | `onRefused` called with `'unauthorized'` |

      **Re-point from 401 to 403, assertions untouched.** These exercise the terminal state's exits. They are green before and after, and the PR names them:
      *Makes exactly one fresh attempt on a Degraded-to-Healthy recovery, and refuses again with no more* ·
      *Makes no further POST once a refused tile unmounts* ·
      *Makes exactly one POST for the new camera on a camera swap away from a refused session* ·
      *Lifts a reported refusal when the viewer unmounts* ·
      *Lifts a reported refusal when the stream goes Offline without a remount*.

      **Characterisation, unmodified:** *Reads Access refused on a 403 "forbidden" with resilience kind forbidden* ·
      *Stays on Reconnecting… for a 403 "stream unavailable" / for a 500 / when the WHEP fetch rejects* ·
      *Reports forbidden once…* · *Reports nothing for a 403 stream unavailable…* · *Reports nothing when the WHEP fetch rejects* ·
      *Reports live once the session connects* · *Lifts nothing on unmount when no refusal was reported*.

- [ ] T002 [P] [US1] **Kiosk tile, red.** Using the existing WHEP harness, add *Reaches Live on its own after a 401 and reports no refusal to the wall*. This is the issue's single-tile case at the kiosk's own seam: `CameraTile` with the real stream read, an `onRefused` spy, WHEP answering 401 then admitting. **Expected red**: `onRefused` called with `'unauthorized'`, and the tile reads *Access refused*.
      File: `apps/kiosk-web/src/features/cell/CameraTile.test.tsx`

- [ ] T003 [P] [US1] **End to end, red, on the seeded 9-tile live wall.** New file `e2e/kiosk-tile-recovers-from-a-401.spec.ts`. Reuse `signInToKiosk`, `readLiveVideoWall` and the WHEP route pattern from `e2e/kiosk-credential-refused.spec.ts`. Every test asserts its own interception counts before anything that depends on them (the spec 051 pattern).
      - **E1** *one tile refused 401 once comes back to Live on its own, with no reload and no wall-credential state*. Only the first WHEP POST is fulfilled with 401, and the rest continue. Assert exactly 1 refusal, ≥ 2 POSTs to that tile's path, no navigation, then within 60 s: no *Access refused* text, no `wall-credential-state`, and every tile live (use the live assertion the existing wall specs use). **Expected red**: *Access refused* stays visible on that tile, so the `toHaveCount(0)` times out.
      - **E2** *a wall whose every WHEP POST is refused 401 shows no wall-credential state, calls no token endpoint for it, and returns to Live once admitted*. Refuse every POST for 20 s, counting token-endpoint calls from the first refusal. Assert no `wall-credential-state`, `wall-credential→renewing` logged 0 times, and token calls 0. Then stop refusing, and every tile is live within 60 s. **Expected red**: the notice *"This display's access was refused…"* is visible, `renewing` is logged once, and token calls are 1.
      - **Retire** `recovers`, `refused: invalid_grant` and `unreachable` from `e2e/kiosk-credential-refused.spec.ts`. They assert the outcome of a wall renewal triggered by WHEP 401s, which FR-006 removes (plan §5). Keep `mixed` **with its body unmodified** as characterisation, and remove only the helpers and constants left unused. List all three retired names in your report.
      - Observe E1/E2 red locally against the AppHost (one stack per machine). If the stack cannot boot, say so verbatim, quote the vitest red from T001/T002 as the evidence at the same seam, and say that the e2e red was not observed.

- [ ] T004 [US1] **Characterisation run, green, before any implementation.** Run and quote:
      - the T001 characterisation and re-pointed cases;
      - `apps/shared/src/ui/composites/FrameCapture.test.tsx` *Abandons a capture whose WHEP offer is refused without waiting for the timeout*;
      - the kiosk wall-credential suites `wallCredential.test.ts`, `useWallCredential.test.ts`, `LayoutGridWallCredential.test.tsx` and `WallCredentialNotice.test.tsx`, which stay untouched until #3331;
      - e2e `mixed`;
      - the full vitest suites of `apps/shared`, `apps/kiosk-web` and `apps/management-web`, so that any other test pinning the old 401 behaviour shows up now and not in 4b.

      Depends on T001–T003.

## Phase 4b: implementation (frontend-engineer; may not edit T001–T004's tests)

- [ ] T010 [US1] Plan D1: split the rejection branch. `'unauthorized'` → `whep-unauthorized` line + `scheduleRetry(UNAUTHORIZED_MESSAGE)`, and `'forbidden'` unchanged. Narrow the terminal predicate. Correct the `onRefused` doc and the hook docblock. No renewal call (D2). No change to `scheduleRetry`, the ladder constants or `attemptRef` handling.
      File: `apps/shared/src/ui/composites/useWhepSession.ts`. Depends on T004.
- [ ] T011 [P] [US1] `onRefused` doc comment: "terminally refuses (403)". File: `apps/shared/src/ui/composites/CameraViewer.tsx`
- [x] T012 [P] [US1] Add one line under each header: *"Amended by spec 507 (#3302): a WHEP 401 is retried on the ladder; only a 403 is terminal."*
      Files: `specs/233-a-refusal-is-not-a-reconnect/spec.md`, `specs/439-the-wall-that-knows-its-own-credential/spec.md`
- [ ] T013 [US1] Gates: `prettier --check`, eslint and `tsc --noEmit` for `apps/shared`, `apps/kiosk-web` and `apps/management-web`, plus the three vitest suites. Every T001–T003 red case is now green, and every T004 case is still green **unmodified**. Quote the outputs. Depends on T010–T012.

## Phase 5: verify

- [ ] T020 [US1] Spec §4 steps 1–6, live. Record the recovery time after `stream-distribution` restarts (expected ≤ 18 s + first frame), the stub calls per tile per minute under a 403, 429 or 500 stub (expected ≤ 5), the browser status for each stub status (expected 401, confirming §1 c live), the single-tile layout, and the console. Run the timings twice.
      File: `specs/507-a-401-is-not-a-verdict/verification.md`

## Phase 6: review

- [ ] T030 `frontend-reviewer` on the diff.
- [ ] T031 `security-reviewer`: a refusal on the credential path now retries. Check the R1 bound against spec 208's ceiling, that no renewal trigger was added (D2), and that no token or server body reaches the hint or the logs. Then run `/security-review` as well.
- [ ] T032 `/code-review`.

## Dependencies and parallelism

**No foundational blocker**: nothing touches Shared.Kernel, Shared.Contracts, AppHost or an Aspire resource.

- **4a**: T001 (shared test file), T002 (kiosk test file) and T003 (the two e2e files) own disjoint files and run `[P]`. T004 runs after all three.
- **4b**: T010 waits on T004. T011 and T012 are disjoint from T010 and from each other `[P]`. T013 closes.
- **After merge**: #3331 (deletion of `wallCredential.ts`, `useWallCredential.ts`, `WallCredentialNotice.tsx`, the `credentialGeneration` key and their tests) becomes a behaviour-preserving refactor. Its enrolment is the owner's call.
