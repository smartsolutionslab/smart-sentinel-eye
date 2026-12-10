# Plan 507: A 401 is not a verdict

**Spec**: [spec.md](./spec.md) · **Phase**: 2 (Plan) · **Issue**: #3302

## 1. Where it lives

A frontend-only change to one hook in `apps/shared`. No bounded context is involved, so `Shared.Contracts`, C#, AppHost, `mediamtx.yml`, `WhepClient` and the authorize hook all stay unchanged. DDD layering, §II value objects and NetArchTest do not apply. ADR-0169 holds: the composite still takes no Redux dependency and gains no new import.

| File | Change |
|---|---|
| `apps/shared/src/ui/composites/useWhepSession.ts` | Split the refusal branch in the `connect()` rejection handler (`:382-395`): `'unauthorized'` goes onto the ladder with a fixed hint and its own resilience line, and `'forbidden'` is unchanged. Add one message constant. Narrow `isRefusal` (`:78-80`) to the terminal kind. Correct the `onRefused` doc (`:16-17`) and the hook docblock (`:123-133`) |
| `apps/shared/src/ui/composites/CameraViewer.tsx` | Doc comment on `onRefused` (`:25`): terminal means 403. **US2**: classify `queryError` (403/404) and pass `streamReadRefused` (D5) |
| `apps/shared/src/ui/composites/useWhepSession.ts` (US2) | Optional `streamReadRefused` option (default `false`), one branch in the session effect beside the Offline branch, one message constant, one dependency. Plus security review's one comment line at `:383-385` (D6) |
| `apps/shared/src/api/problemDetail.ts` (US2) | Doc only: `isForbidden` / `isNotFound` say "read by `useRevocationFallback` only" (`:44-46`, `:60-61`); name `CameraViewer` as the second reader |
| `apps/kiosk-web/**`, `apps/management-cameras/**` | **No source change.** `CameraTile` and `CameraDetailViewer` already pass `queryError`. `useWallCredential` never receives `'unauthorized'` again, so the wall state is unreachable. Deleting it is #3331 |
| `specs/233-*/spec.md`, `specs/439-*/spec.md` | One "amended by spec 507" line under each header, for traceability |

## 2. Design

### D1: Split the branch; reuse `scheduleRetry` as it is

```ts
const UNAUTHORIZED_MESSAGE = 'The stream server did not admit this viewer. Reconnecting…';

function isTerminalRefusal(cause: unknown): cause is WhepError & { kind: 'forbidden' } {
  return cause instanceof WhepError && cause.kind === 'forbidden';
}

client.connect(videoEl, controller.signal).catch((cause: unknown) => {
  if (disposed || controller.signal.aborted) return;
  if (isTerminalRefusal(cause)) {
    // unchanged: whep-refused, transitionTo('error', REFUSED_MESSAGE), onRefused(kind)
    …
    return;
  }
  if (cause instanceof WhepError && cause.kind === 'unauthorized') {
    logResilienceEvent('stream', 'whep-unauthorized', { cameraIdentifier });
    scheduleRetry(UNAUTHORIZED_MESSAGE);
    return;
  }
  scheduleRetry(cause instanceof Error ? cause.message : String(cause));
});
```

The shape above is illustrative. The engineer keeps it within ADR-0084's limits and keeps the comment rule (a short why, pointing at ADR-0133).

- **No new state, timer or ref.** `scheduleRetry` already clears the media timers, transitions to `'reconnecting'`, takes the jittered delay from `attemptRef` and bumps `retryNonce`. The retry re-runs the session effect, which builds a fresh `WhepClient` that reads `getTokenRef.current()` at POST time. That is FR-003, and it already holds.
- **`attemptRef` is not reset on a 401.** The ladder climbs to its cap and resets only on media confirmation (`confirmMedia`, `:289-297`), exactly as for network failures. That is what paces R1.
- **No teardown concern.** `WhepClient.connect` already tears down locally on any rejection, and a refused POST has no `Location` to DELETE.
- **`refusalReported` stays false on a 401**, so `onRefusalLifted` never fires for one. Nothing is reported, so nothing has to be lifted.

### D2: No renewal from the hook (spec A1)

The bearer the POST presents is the one the 5 s stream poll presents to `GET /streams/{id}`. `gatewayBaseQuery` already answers that poll's 401 with the single-flight renewal (`gateway.ts:126-139`). Adding a renewal trigger to `useWhepSession` would duplicate it for the "bad bearer" case. It would do nothing for the transient cases. And it would put a refresh-token grant on Keycloak per tile per ladder step during every hook outage. So the hook adds none. FR-003's test proves that a token renewed by anyone reaches the next attempt.

### D3: A 401 is not reported (FR-006). The wall machinery goes quiet and stays in the tree

`onRefused` now means "terminally refused", which is a 403. `wallCredential.ts`'s predicate needs every tile on `'unauthorized'`, and that never happens again, so the wall state, its renewal and the `credentialGeneration` remount are unreachable through the product. **Removing them is a pure refactor, so it is not done here** (ADR-0036: "a bug fix changes the bug, nothing else"; ADR-0144: a refactor that is also a fix is two issues). It is #3331, which the owner has already filed. The kiosk unit suites drive that machinery through a mocked `CameraViewer` (`LayoutGridWallCredential.test.tsx:76-90`) or directly, so they stay green and unmodified until #3331 deletes them with their code.

### D4: The 403 path keeps every exit

Spec 233 FR-003 still holds for `'forbidden'`: camera change, `whepUrl` change, Offline→non-Offline, Degraded→Healthy, and remount. No code changes there.

### D5: A policy answer on the read stops the session (US2)

**Where the decision lives.** It cannot live in the session machine alone: `useWhepSession` sees only `whepUrl`, `streamState` and `streamError`, never the read's error. It cannot live in `useCameraStream` without changing both app wrappers' props. `CameraViewer` already receives `queryError` from both wrappers (`CameraTile.tsx:13-14`, `CameraDetailViewer.tsx:13-14`). So the composite classifies, and the session machine acts. Everything stays in `apps/shared`.

```ts
// CameraViewer.tsx
const streamReadRefused = isForbidden(queryError) || isNotFound(queryError);
useWhepSession({ …, streamReadRefused });

// useWhepSession.ts, session effect
if (!whepUrl || !videoEl) return undefined;           // unchanged: nothing loaded → today's failed-read
if (streamReadRefused) {                               // new, before Offline (FR-012)
  logResilienceEvent('stream', 'stream-read-refused', { cameraIdentifier });
  transitionTo('error', READ_REFUSED_MESSAGE);
  return undefined;
}
if (offlineMessage !== null) { … }                     // unchanged
…
}, [whepUrl, offlineMessage, streamReadRefused, retryNonce, transitionTo, cameraIdentifier]);
```

The shape is illustrative. It is the **Offline branch's own pattern**: a derived prop, judged inside the effect, with the same `set-state-in-effect` reasoning already written there (`:241-247`). It is not a new idiom. `problemDetail.ts` is a pure module with no imports, so ADR-0169's no-Redux rule for composites holds.

**What the dependency buys.** When the flag rises, React runs the previous session's cleanup: `client.close()` (WHEP `DELETE`, fire-and-forget), the retry timer cleared, media timers cleared. Then it runs the new branch. A live session or a pending ladder step ends within one poll. When the flag falls, the effect re-runs and POSTs at once.

**RTK's `data` vs `currentData`, and spec 502 (#3297, branch `fix/3297-kiosk-wall-survives-refetch-error`, `useLayoutData.ts`).** Both rest on the same RTK fact: a rejected refetch keeps the cache entry's `data`, and `currentData` is per argument.
- Spec 502 renders a layout from retained data through **every** failed refetch, 403/404 included (its A-1). Its reason: a tile set already on screen discloses nothing new, and "video is authorized per stream".
- **This read is that per-stream authorization.** The retained value here is not content already shown. It is a **capability**, a URL the viewer goes on acting on.
- So for 5xx and network failures this plan reaches spec 502's conclusion: keep the last good value. For 403/404 it reaches the opposite one: stop acting on it.
- `currentData` (spec 157) still handles the camera swap, and nothing here changes `useCameraStream` or `useLayoutData`.

**Why `error` and not a strike count (spec A3).** RTK keeps `error` through a refetch's `pending` and deletes it on `fulfilled`, so the flag is stable across the 5 s poll and falls on the first success. T006 asserts that against the real store. If RTK cleared `error` at `pending`, the tile would POST once per poll, and T006 would fail red for that reason.

### D6: One comment line (security review)

At `useWhepSession.ts:383-385`, beside the 401 branch's existing comment, add one line under the CLAUDE.md comment rule: *a refused POST creates no session, so a retry duplicates nothing (ADR-0143)*. The retry's justification belongs where the retry is.

## 3. Why the change does not hammer the hook

Spec R1 has the arithmetic. The mechanism:

1. **Policy refusals are stopped one step earlier.** A POST needs a `whepUrl`, and only a `GET /streams/{id}` with `sse.streams.read` and the stream's fab yields one (`StreamEndpoints.cs:43-54`). The hook asks for the same scope and the same fab (`AuthorizeWhepCommandHandler.cs:62-65,130-134`). A viewer refused on policy at mount never reaches the hook.
2. **Revocation mid-session is stopped by the read (US2, D5).** The read and the hook refuse from the same token renewal onward, and within one poll the read's 403/404 takes the tile off the ladder. The revoked population costs ≤ 1–2 POSTs per tile, then nothing.
3. **The cap paces transient causes**: ≤ 5 POSTs/min/tile, plus health flaps. They all draw on **one** 2000/min partition shared by every tile in the deployment, because the partition is keyed on MediaMTX's single source address. About 400 tiles on the ladder fill it, after which admission slows (spec R1, R2). The ±20% jitter (spec 011 SC-005) keeps a wall's tiles from moving in lockstep.
4. **No Keycloak traffic is added** (D2).
5. **The rate limiter is untouched.** Spec 208's partition, ceiling and logging stay exactly as they are.

## 4. Messaging and boundaries

None. No domain or integration events, no RabbitMQ, no HTTP contract. The only cross-component signal is the existing `onRefused` callback, whose contract narrows (D3).

## 5. Tests (phase 4a, test-writer)

The harnesses already exist, so no new fakes are needed:

- `CameraViewerRefusal.test.tsx`: `FakePeerConnection`, `fetchMock`, fake timers, `Math.random` pinned to 0.5 (jitter factor 1.0), `resilienceLines`, `postCount`.
- `CameraTile.test.tsx`: the kiosk wrapper with the real RTK stream read and a WHEP fake.
- `e2e/kiosk-credential-refused.spec.ts`: the WHEP route interceptor, `countResilienceLines`, `openTheLiveWall`, and the seeded 9-tile wall (`e2e/support/live-video-wall.ts`).

tasks.md T001–T004 list every test, its colour and its expected red reason.

**Existing tests whose stimulus moves from 401 to 403.** These five cases exercise the *terminal state's exits*, not the 401 itself, and used 401 as their convenient refusal. After the fix a 401 no longer reaches that state, so the test-writer re-points them to 403 in 4a, **assertions untouched**. They are green before and after, and the PR names them:

- *Makes exactly one fresh attempt on a Degraded-to-Healthy recovery, and refuses again with no more*
- *Makes no further POST once a refused tile unmounts*
- *Makes exactly one POST for the new camera on a camera swap away from a refused session*
- *Lifts a reported refusal when the viewer unmounts*
- *Lifts a reported refusal when the stream goes Offline without a remount*

**Existing tests that pin the old 401 behaviour, inverted in 4a** (red before, green after):

- *Reads Access refused on a 401 and makes no further POST after sixty seconds*
- *Ends the ladder in refusal when a retry is answered with 401, making no third POST*
- *Refuses a tile with no token at all, rather than retrying*
- *Reports unauthorized once when the WHEP answer is 401*

**E2E tests retired, with the reason recorded.** Three of the four spec 439 e2e tests (`recovers`, `refused: invalid_grant`, `unreachable`) assert the outcome of a **wall renewal triggered by WHEP 401s**. FR-006 removes that trigger. They cannot be re-pointed, because nothing on a WHEP path reaches the wall state any more, and their behaviour is what the owner's issue removes. They are replaced in 4a by T003's two tests, which assert the opposite on the same wall: no wall state, no renewal from refusals, and recovery to Live. This is **not** "deleting a failing test to reach green" (ADR-0144). The tests are replaced before the implementation exists, by the test-writer, and the PR names them. The reviewer should still see them listed explicitly. The fourth test, `mixed`, still holds, so it stays **unmodified** as characterisation.

**US2 re-homes the retired `refused: invalid_grant` test** on the path that now owns that outcome, the stream read (T008, at the frontend reviewer's request). Stream reads answer **401**, and the token endpoint answers `invalid_grant`. Assert `identity-not-authorized` and no `wall-credential-state`. It must be 401: `gatewayBaseQuery` renews only on 401, so a 403 never reaches the not-authorized screen. That 403 case is US2's own e2e (T007). Expected **green before and after** (characterisation): the gateway's renew-on-401 predates this change. **If it is red, stop and report it.** That would be a separate defect, not this change's behaviour.

**US2 harnesses.**
- `CameraViewerReadRefusal.test.tsx` (new) copies `CameraViewerRefusal.test.tsx`'s harness, as that file copied `CameraViewer.test.tsx`'s. It drives `stream` and `queryError` through `rerender`.
- `CameraTile.test.tsx` runs the real RTK store and real 5 s poll (`realWait`). That is the only place T006's "the refusal holds across polls" can be proven.

## 6. Verification (phase 5)

See spec §4. The figure to record is **recovery time after the hook returns**, expected ≤ 18 s + first frame. Also record **stub calls per tile per minute** under a 403 stub, expected ≤ 5. For US2 (spec §4 step 7), record **the time from the renewed token to Access refused**, expected ≤ 5 s, and **hook calls for revoked tiles after that**, expected 0. Run each twice, because the first run after machine churn looks like a regression.

## 7. Constitution check

| Principle | Status |
|---|---|
| §IV latency | N/A for all six legs (spec §7). Recovery is now bounded, at ≤ 18 s + FR-013 |
| §Availability 24/7 | Improved: a tile no longer needs a person after a transient 401 |
| §VII observability | **Browser-only, and no better than before.** `whep-unauthorized` replaces the `whep-refused` console line a 401 used to produce, one per attempt. It reaches no sink (`resilienceLog.ts:14` is `console.info`), so a 401 that never clears reads "Reconnecting…" forever with no alert. The only signal an operator sees is server-side. For the revoked-fab population, US2 bounds `RefusedWhepFab` to ≤ 1–2 Warnings per tile per revocation; throttling it is #3354 (spec R1) |
| §VIII trust boundaries | The hook, its scope check, its fab check and its limiter are untouched, and no new credential flow is added (D2). **"403 stays terminal" is not a security property** here, because the browser cannot reach it (spec §1). What protects a viewer who is not allowed is the read gate plus the hook, and US2 makes the read gate hold mid-session too. A revoked viewer's *live* picture now ends within one poll, where before it ran on. The `Location` origin check is #3355, out of scope |
| §Testing | Red for the new behaviour; characterisation for everything named unchanged |
| ADR-0144 | No ADR written. The decisions being implemented are the user's, recorded on #3302 (11:21 for US1, 12:12 for US2; spec §8) |
