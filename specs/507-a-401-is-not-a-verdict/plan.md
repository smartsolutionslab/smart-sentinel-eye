# Plan 507: A 401 is not a verdict

**Spec**: [spec.md](./spec.md) · **Phase**: 2 (Plan) · **Issue**: #3302

## 1. Where it lives

A frontend-only change to one hook in `apps/shared`. No bounded context is involved, so `Shared.Contracts`, C#, AppHost, `mediamtx.yml`, `WhepClient` and the authorize hook all stay unchanged. DDD layering, §II value objects and NetArchTest do not apply. ADR-0169 holds: the composite still takes no Redux dependency and gains no new import.

| File | Change |
|---|---|
| `apps/shared/src/ui/composites/useWhepSession.ts` | Split the refusal branch in the `connect()` rejection handler (`:382-395`): `'unauthorized'` goes onto the ladder with a fixed hint and its own resilience line, and `'forbidden'` is unchanged. Add one message constant. Narrow `isRefusal` (`:78-80`) to the terminal kind. Correct the `onRefused` doc (`:16-17`) and the hook docblock (`:123-133`) |
| `apps/shared/src/ui/composites/CameraViewer.tsx` | Doc comment on `onRefused` (`:25`) only: terminal means 403 |
| `apps/kiosk-web/**` | **No source change.** `useWallCredential` never receives `'unauthorized'` again, so the wall state is unreachable. Deleting it is #3331 |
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

## 3. Why the change does not hammer the hook

Spec R1 has the arithmetic. The mechanism:

1. **Policy refusals are stopped one step earlier.** A POST needs a `whepUrl`, and only a `GET /streams/{id}` with `sse.streams.read` and the stream's fab yields one (`StreamEndpoints.cs:43-54`). The hook asks for the same scope and the same fab (`AuthorizeWhepCommandHandler.cs:62-65,130-134`). A viewer refused on policy at mount never reaches the hook.
2. **The cap paces the residual case** (revocation mid-session): ≤ 5 POSTs/min/tile, plus health flaps, which R1's frozen read cannot produce. They all draw on **one** 2000/min partition shared by every tile in the deployment, because the partition is keyed on MediaMTX's single source address. About 400 refused tiles fill it, after which admission slows (spec R1, R2). The ±20% jitter (spec 011 SC-005) keeps a wall's tiles from moving in lockstep.
3. **No Keycloak traffic is added** (D2).
4. **The rate limiter is untouched.** Spec 208's partition, ceiling and logging stay exactly as they are.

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

## 6. Verification (phase 5)

See spec §4. The figure to record is **recovery time after the hook returns**, expected ≤ 18 s + first frame. Also record **stub calls per tile per minute** under a 403 stub, expected ≤ 5. Run each twice, because the first run after machine churn looks like a regression.

## 7. Constitution check

| Principle | Status |
|---|---|
| §IV latency | N/A for all six legs (spec §7). Recovery is now bounded, at ≤ 18 s + FR-013 |
| §Availability 24/7 | Improved: a tile no longer needs a person after a transient 401 |
| §VII observability | **Browser-only, and no better than before.** `whep-unauthorized` replaces the `whep-refused` console line a 401 used to produce, one per attempt. It reaches no sink (`resilienceLog.ts:14` is `console.info`), so a 401 that never clears reads "Reconnecting…" forever with no alert. The only signal an operator sees is server-side, and for the revoked-fab population it is now *louder*: `RefusedWhepFab` fires a Warning on every ladder step (spec R1) |
| §VIII trust boundaries | Unchanged: the hook, its scope check, its fab check and its limiter are untouched. No new credential flow (D2) |
| §Testing | Red for the new behaviour; characterisation for everything named unchanged |
| ADR-0144 | No ADR written. The decision being implemented is the owner's `agent:ready` on #3302 (spec §8) |
