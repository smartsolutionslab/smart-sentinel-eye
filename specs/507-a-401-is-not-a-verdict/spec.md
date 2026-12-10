# Spec 507: A 401 is not a verdict

**Issue**: #3302 · **Branch**: `fix/3302-whep-401-retries` · **Phases**: 1–3 (Specify, Plan, Tasks)
**Date**: 2026-12-10 · **Base**: `397f8ad2` (cut from `origin/develop`)
**Context**: frontend only. `apps/shared/src/ui/composites/useWhepSession.ts` (used by `kiosk-web` and `management-web`). No bounded context, no C#, no contract change, no AppHost or MediaMTX change.
**Engineer**: `frontend-engineer` · **Reviewers**: `frontend-reviewer` + `security-reviewer` (a refusal on the credential path starts retrying; the authorize hook's rate limit is in play)
**Lane**: autonomous (ADR-0144)
**Phase 4a colour**: **RED** (§6). A 401 stops being terminal.
**ADRs**: ADR-0037 (phases), ADR-0144 (lane), ADR-0139 (new behaviour observed red), ADR-0036 (smallest change), **ADR-0133** (an unrecognised cause is recoverable: governing), ADR-0143 (a retry has to be justified), ADR-0161 (the hook's fab refusal), ADR-0153 (one StreamDistribution instance, so the hook has restart windows), ADR-0118 (one telemetry sink, which the browser's resilience line does not reach: FR-004), ADR-0080 / ADR-0131 (browser and kiosk auth; silent renewal), ADR-0109 (disjoint files).
**Constitution**: §IV: **N/A for all six legs** (§7). §Availability (24/7): this is the change. §Testing: new behaviour starts red.
**Amends**: spec 233 FR-001 (a 401 is no longer terminal) and spec 439's constraint "tiles never re-enter a retry ladder on 401". §8 records the authority for that.
**New ADR needed**: **No** (§8).

---

## 1. The premises, checked against `397f8ad2`

| # | Claim (issue / brief) | Verdict | Evidence |
|---|---|---|---|
| a | `useWhepSession` treats a refusal as terminal and arms no timer | **Holds.** | `apps/shared/src/ui/composites/useWhepSession.ts:384-392`: `isRefusal(cause)` → `transitionTo('error', REFUSED_MESSAGE)`, `onRefused(kind)`, `return`. `isRefusal` (`:78-80`) is `'unauthorized' \|\| 'forbidden'`. Only `scheduleRetry` (`:276-287`) arms a retry timer, and the refusal branch never reaches it. |
| b | The wall-level recovery needs ≥2 tiles, all refused within 10 s, and renews once per episode | **Holds, and it is narrower than stated.** | `apps/kiosk-web/src/features/cell/wallCredential.ts:12` (`MINIMUM_TILES = 2`), `:19-27`: **every mounted tile** must carry a `'unauthorized'` record, so one tile that is Offline, live or connecting blocks it (`:23`). `useWallCredential.ts:99-104`: `attempted.current` latches one renewal per episode. `:72-78`: the episode ends only when a tile goes live. `:130-133`: only a new access token lifts a failed renewal. `LayoutGrid.tsx:162`: the remount key `${item.key}:${credentialGeneration}`. |
| c | MediaMTX maps every non-2xx from `/streams/authorize` to a 401 for the viewer | **Holds. Read in source and measured, not just "plausible".** | MediaMTX **v1.21.0** (pinned, `src/AppHost/AppHost.cs:193`), `internal/auth/manager.go` `authenticateHTTP`: `res.StatusCode < 200 \|\| res.StatusCode > 299` → `fmt.Errorf("server replied with code %d…")`, and a transport failure → `fmt.Errorf("HTTP request failed: %w")`. `Authenticate` wraps both in `*auth.Error`. `internal/servers/webrtc/http_server.go` `onWHIPPost`: `errors.AsType[*auth.Error](res2.err)` → `writeErrorNoLog(ctx, http.StatusUnauthorized, fmt.Errorf("authentication error"))` on **both** branches. `AskCredentials` only adds a `WWW-Authenticate` header. **Measured before**: spec 119 phase 5 (hook 500 → browser 401 in 3.41 s, hook 401 → browser 401 in 4.06 s), and #2871 (hook 429 → 401 on the `api` action, which uses the same `authenticateHTTP`; recorded at `src/StreamDistribution/Api/Program.cs:31-36`). |
| d | What the hook itself answers | **See the table below.** | `src/StreamDistribution/Application/Commands/AuthorizeWhepErrors.cs`, `…/Handlers/AuthorizeWhepCommandHandler.cs`, `src/StreamDistribution/Api/StreamEndpoints.cs`, `src/StreamDistribution/Api/Program.cs`. |
| e | "Only 403 terminal" separates a genuine refusal from a transient one | **Does not hold.** | Every row below reaches the browser as the same `401 {"status":"error","error":"authentication error"}`. The browser never sees a 403 from this hook, so `WhepClient`'s `'forbidden'` and `'stream-unavailable'` kinds (`apps/shared/src/streaming/WhepClient.ts:281-289`) are **unreachable in this deployment**. Read literally, "only 403 terminal" means "nothing terminal". |

**What the hook answers, and what the viewer sees:**

| Cause | Hook answers | Where | Viewer sees | Nature |
|---|---|---|---|---|
| Token missing | 401 `WHEP_UNAUTHORIZED` | `AuthorizeWhepCommandHandler.cs:47-50` | 401 | credential |
| Token malformed, expired or bad signature | 401 `WHEP_UNAUTHORIZED` | `:52-58`, `AuthorizeWhepErrors.cs:13-17` | 401 | credential (transient if renewal is due) |
| Realm unreachable | 401 `WHEP_IDENTITY_PROVIDER_UNAVAILABLE` | `:150-153`, `AuthorizeWhepErrors.cs:89-93` | 401 | **transient** |
| No `sse.streams.read` | 403 `WHEP_FORBIDDEN` | `:62-65` | **401** | policy |
| Stream in a fab the token does not name | 403 `WHEP_FAB_NOT_AUTHORIZED` | `:130-134` (ADR-0161) | **401** | policy |
| Stream Offline | 403 `WHEP_STREAM_UNAVAILABLE` | `:136-139` | **401** | transient (the tile's own stream read reports Offline separately) |
| Publish/api/unknown action, invalid path | 403 | `:79-113`, `StreamEndpoints.cs:417-420` | **401** | never a viewer's read |
| Over the `whep` partition's ceiling (2000/min, one partition per MediaMTX source address) | **429** | `StreamEndpoints.cs:76`, `Program.cs:19-22,71-121` | **401** | **transient** |
| StreamDistribution restarting (one instance, ADR-0153) or crashing | no answer / 5xx | n/a | **401** | **transient** |

### What the issue misses: the gate that decides policy sits one step earlier

A tile only POSTs WHEP when it has a `whepUrl` (`CameraViewer.tsx`, `whepUrl: stream?.whepUrl`). That URL comes only from `GET /streams/{id}` (`apps/shared/src/hooks/useCameraStream.ts:16`, polled every 5 s), which requires **the same scope**, `sse.streams.read` (`StreamEndpoints.cs:43-54`), and is **fab-filtered** to a 404 outside the caller's fabs (spec 016 FR-006). It presents **the same bearer**. So the hook's two policy refusals, scope and fab, are already refused by the read at mount, and a viewer they apply to never reaches the hook.

The read also already **owns renewal**. `gatewayBaseQuery` answers a 401 by calling the single-flight `renewSessionOnce()` and retrying (`apps/shared/src/api/gateway.ts:126-139`). If the bearer is the problem, the 5 s poll renews it.

**Residual**: RTK Query keeps the last `currentData` when a refetch fails, and `failedRead` needs `stream === undefined` (`apps/shared/src/ui/composites/cameraViewer/viewerStatus.ts:53`). So a viewer whose authority is **revoked mid-session** keeps its `whepUrl`. That is the only population for which a retried 401 is a genuine refusal. §5 R1 bounds it.

### #2157

#2157 says nothing about refusals. It records a different fact this spec relies on: the owner decided (comment of 2026-10-21) that `useWhepSession` is on spec 002 FR-013's 3 s click-to-first-frame path and **not** on any constitution §IV leg. #2157 asks for a separate restructuring that is still deferred, and nothing here restructures the state machine.

---

## 2. User stories

### US1 (P1): A tile refused 401 comes back by itself

An operator watching a wall, or a console user viewing one camera, whose tile was answered 401 sees **Reconnecting…** instead of **Access refused**. The tile retries on the existing capped ladder, presenting whatever token is current at each attempt. It goes **Live** once the stream server admits it again, with no reload or remount.

**Why P1**: this is the whole issue. Today a single-tile layout, a wall with one Offline camera, or one camera reconnecting during a StreamDistribution deploy stays dark until someone reloads (§1 a–b).

**Independent test**: render `CameraViewer` with a WHEP endpoint that answers 401 and then 201. The tile reads *Reconnecting…*, a second POST follows after the first backoff step, and the tile reads *Live* without being remounted.

### US1 also covers: a 403 is unchanged

A 403 that does not mean "unavailable" stays terminal, exactly as spec 233 made it. It is unreachable through MediaMTX 1.21.0 (§1 e). It is kept because the issue asks for it, a future MediaMTX that forwards the hook's status would make it reachable, and keeping it costs nothing.

---

## 3. Acceptance scenarios

```gherkin
Feature: A WHEP 401 is retried, not final

  Background:
    Given a CameraViewer for camera "cam-42" whose stream health is Healthy

  # Happy path: the new behaviour
  Scenario: A 401 puts the tile on the reconnect ladder
    Given the WHEP endpoint answers the offer with 401
    When the tile attempts to connect
    Then the tile reads "Reconnecting…"
    And its hint reads "The stream server did not admit this viewer. Reconnecting…"
    And the hint does not contain the server's response body
    And a second WHEP POST is made after the first backoff step
    And one resilience line "whep-unauthorized" naming "cam-42" is logged per refused attempt
    And no "whep-refused" line is logged

  Scenario: A tile refused 401 goes live when the server admits it
    Given the WHEP endpoint answers 401 once and then admits the offer
    When the retry fires and the session produces a frame
    Then the tile reads "Live"
    And the tile was not remounted

  Scenario: The retry presents the token current at the attempt
    Given getToken resolves "stale" and then "renewed"
    And the first WHEP POST is answered 401
    When the retry fires
    Then the second POST carries "Authorization: Bearer renewed"

  Scenario: Repeated 401s are paced by the capped ladder
    Given the WHEP endpoint answers every offer with 401
    When the tile has been retrying for 60 seconds
    Then consecutive POSTs are never closer together than the ladder's step allows
    And once the ladder reaches its cap, consecutive POSTs are at least 12 seconds apart

  Scenario: A 401 is not reported to the owner as a refusal
    Given the tile has an onRefused callback
    When the WHEP endpoint answers 401
    Then onRefused is not called

  # Conflict: what stays terminal
  Scenario: A 403 "forbidden" is still terminal
    Given the WHEP endpoint answers 403 with body "forbidden"
    When the tile attempts to connect
    Then the tile reads "Access refused"
    And onRefused is called once with "forbidden"
    And after 60 seconds exactly one WHEP POST has been made

  # Transient failures: unchanged
  Scenario Outline: Other failures stay on the ladder as before
    Given the WHEP endpoint answers <response>
    Then the tile reads "Reconnecting…" and a second POST follows the first backoff step
    Examples:
      | response                           |
      | 403 with body "stream unavailable" |
      | 500                                |
      | a network failure (fetch rejects)  |

  # Bad request / auth: no credential at all
  Scenario: A tile with no token retries, and succeeds once a token exists
    Given getToken resolves null and then "fresh"
    And the WHEP endpoint answers 401 to a POST with no Authorization header and admits one with a bearer
    When the retry fires
    Then the second POST carries "Authorization: Bearer fresh"
    And the tile reads "Live"

  # The wall
  Scenario: A wall whose tiles are all answered 401 shows no wall-credential state
    Given a kiosk wall with 9 tiles
    When every WHEP POST is answered 401 for 20 seconds
    Then no tile reads "Access refused"
    And the wall shows no "wall-credential-state" element
    And the token endpoint is not called because of those refusals
    When the WHEP endpoint admits offers again
    Then every tile reads "Live" without a reload

  Scenario: One refused tile on a live wall recovers on its own
    Given a kiosk wall with 9 tiles
    When exactly one tile's first WHEP POST is answered 401
    Then that tile reads "Live" within 60 seconds without a reload
    And the wall shows no "wall-credential-state" element

  # Frame capture: unchanged
  Scenario: A frame capture refused 401 still fails fast
    Given the overlay editor's frame capture is in flight
    And the WHEP endpoint answers 401
    Then onFailed fires before the 10-second capture timeout
```

---

## 4. End-to-end test procedure (phase 5)

1. Boot the AppHost (`MSYS_NO_PATHCONV=1`, one stack per machine). Open the seeded 9-tile live wall in `kiosk-web` and note every tile reading **Live**.
2. **Hook down** (the issue's deploy case): stop the `stream-distribution` resource from the Aspire dashboard, then force the tiles to reconnect by restarting one MediaMTX path, following the memory note "provoking a stream outage", or by reloading the wall. **Observe**: affected tiles read **Reconnecting…** with the hint *"The stream server did not admit this viewer. Reconnecting…"*, never *Access refused*. There is no wall-credential notice. The console shows `whep-unauthorized` lines.
3. Start `stream-distribution` again. **Observe**: every tile is **Live** within the cap of its ladder (≤ 18 s after the hook answers) plus first-frame time, with nothing touched. **Record the measured figure.**
4. **Refusal by status** (spec 119 and spec 233's technique): `PATCH /v3/config/global/patch` on MediaMTX's API to point `authHTTPAddress` at a stub answering, in turn, `403`, `429` and `500`. For each, record that the browser sees 401 (confirming §1 c live) and that the tiles retry. **Count stub calls per tile per minute: expect ≤ 5** (§5 R1). Restore the real hook and observe recovery without a reload.
5. **Single-tile layout**: a published 1×1 layout shows the same recovery. This is the case spec 439 could never cover.
6. **Management console**: repeat step 2 on `CameraDetailPage`. The tile reads *Reconnecting…* and recovers. Open the overlay editor's frame capture during the outage: it fails fast with its could-not-capture message, without the 10 s wait.

---

## 5. Requirements

- **FR-001**: When `WhepClient.connect()` rejects with a `WhepError` of kind `'unauthorized'`, `useWhepSession` MUST call `scheduleRetry` on the existing ladder (`RETRY_BASE_MS` 1 s, `RETRY_CAP_MS` 15 s, ±20% jitter). It MUST NOT enter `'error'`. This amends spec 233 FR-001.
- **FR-002**: A rejection of kind `'forbidden'` MUST keep today's behaviour exactly: `'error'`, `REFUSED_MESSAGE`, one `whep-refused` line, `onRefused('forbidden')`, no timer. Spec 233 FR-003's exits are unchanged.
- **FR-003**: A retry after a 401 MUST present the token `getToken()` resolves **at that attempt**. This already holds through `getTokenRef` and `WhepClient.postOffer`, and it is asserted, not built.
- **FR-004**: Each 401 MUST emit `logResilienceEvent('stream', 'whep-unauthorized', { cameraIdentifier })` once per refused attempt. This replaces the `whep-refused` line the 401 used to produce. **It is a browser-console line and nothing more.** `logResilienceEvent` only calls `console.info` (`apps/shared/src/observability/resilienceLog.ts:14`) and nothing forwards it to ADR-0118's sink, so it serves Playwright and a remote-debug session, not an operator. **A tile whose 401 never clears reads "Reconnecting…" forever, and nothing in the browser alerts anyone.** The only signal an operator can see is server-side, in the hook's own logs (R1).
- **FR-005**: The hint on a 401 MUST be the fixed text **"The stream server did not admit this viewer. Reconnecting…"**. It MUST NOT carry the server's body, because MediaMTX's body is JSON noise (spec 233 FR-005).
- **FR-006**: A 401 MUST NOT be reported through `onRefused`, and `onRefused`'s contract becomes "terminally refused (403)". **Consequence**: `useWallCredential` never receives `'unauthorized'`, so the spec 439 wall-credential state is unreachable through the product. The code stays in place: its **deletion is #3331**, a behaviour-preserving refactor once this lands (§9). **Accepted at phase 6**: the code is *unreachable*, not half-dead. After the change, `onRefused` only ever emits `'forbidden'`, and the wall predicate needs `'unauthorized'` on every tile, so no input reaches the wall state.
- **FR-007**: `useWhepSession` MUST NOT trigger a credential renewal of its own on a 401 (assumption A1).
- **FR-008**: `management-web`'s viewers (`CameraDetailPage`, `TileView`, `OverlayDraftForm`, `LayoutEditorDialog`) get FR-001's behaviour through the same hook, with no change to their source. `FrameGrabber`'s fail-fast arm already covers `'reconnecting'` (`FrameGrabber.tsx:110`), so a capture refused 401 still fails fast.
- **NFR-001**: No change to steady-state timing on any §IV leg (§7). Recovery after the cause clears is bounded by one ladder step: ≤ 15 s × 1.2 = **18 s**, plus spec 002 FR-013's first-frame time.

### Assumptions (marked; the owner may overturn any at review)

- **A1: "renew the session" is satisfied by the renewal owner that already exists.** The issue says *"On 401, renew the session and retry"*. The bearer a WHEP POST presents is the same bearer the tile's 5 s stream poll presents to `GET /streams/{id}`, and that poll already answers a 401 with the single-flight renewal (§1). Two cases follow. If the bearer is bad, the poll renews it within ≤ 5 s and the ladder's next attempt reads the new token (FR-003). If the REST API accepts the bearer, the WHEP 401 is not about the bearer (§1 d's transient rows), and renewing cannot help. A renewal call per WHEP 401 would also send a refresh-token grant to Keycloak per tile per ladder step during every hook outage. That is a new retry trigger on a credential path, and ADR-0143 says such a trigger must be justified. Spec 439 needed a security review for adding exactly that kind of trigger. **If the owner wants an explicit renewal anyway**, the smallest form is a single-flight `renewSession()` on the **first** 401 of an episode, and it is a follow-up, not this change.
- **A2: no attempt ceiling.** Following ADR-0133, "it never gives up. There is nobody at the wall". The ladder's cap paces the retries, and nothing stops them.

### Risks

- **R1: a viewer whose authority is revoked mid-session retries until something else stops it.** §1 shows this is the only population for which a retried 401 is a genuine refusal. It is bounded:

  - **Per tile.** At the cap each tile makes ≤ 1 POST per 12 s (15 s × the 0.8 jitter floor), so **≤ 5/min/tile**, and ≈ 3/min once MediaMTX's measured 3.4–4.1 s refusal latency is added.
  - **Health flaps add POSTs, but not here.** On top of the ladder, every Degraded→Healthy transition bumps `retryNonce` and POSTs outside the ladder (`useWhepSession.ts:426-429`). So the true per-tile bound is ≤ 5/min **plus flaps**. That term cannot reach R1's population: its stream read is failing, the frozen `currentData` freezes `streamState` with it, and so nothing flaps.
  - **Across the deployment, one budget.** The `whep` partition is keyed on the source address (`Program.cs:94-108`), and every hook call comes from MediaMTX's one address. The ceiling (2000/min, `Program.cs:19-22`) is therefore **one budget for every tile on every wall and every console**, not one per wall or per camera. A revoked 9-tile wall costs ≤ 45/min (≈ 2%). **About 400 refused tiles fill it** (2000 ÷ 5). Past that, healthy opens are answered 429 → 401 and join the ladder too (R2): admission slows, but nothing goes dark for good.

  A disabled kiosk account stops it sooner: at its next renewal it ends on ADR-0133's not-authorized screen, which replaces the wall. A fab removed from a still-valid account does **not** stop it, because the stream read keeps its last `currentData` (§1). Each refused attempt costs the hook one JWT validation, with no Keycloak traffic (A1).

  **Log volume for the revoked-fab case.** Each refused attempt also writes the hook's `RefusedWhepFab` **Warning** (`AuthorizeWhepCommandHandler.cs:132`, `Log.cs:79-80`). Its own message calls it "the only refusal in this handler that signals attempted cross-fab access". It used to fire once per tile per outside trigger. It now fires on every ladder step, ≤ 5/min per tile, indefinitely. **A harmless wall whose fab was removed will read in the server log as sustained cross-fab probing.** This is also the only signal an operator gets for this population (FR-004). The coordinator has sent it to security review, and the outcome is to be recorded here.

  **This is the pre-spec-233 cadence for this one population**, and it is accepted in exchange for every transient population recovering. **ADR-0133's asymmetry**: a wrong recoverable costs one screen a request every few seconds, while a wrong refused costs a whole wall its picture through an outage it would have survived.
- **R2: a 429 feedback loop.** If the ceiling is ever reached, a 429 becomes a 401, which the ladder retries. The ladder's cap and ±20% jitter (spec 011 SC-005) bound and spread the retries, and the fixed window resets every minute. Under the terminal design the same episode darkened every tile it touched, permanently.
- **R3: the spec 439 wall notice disappears from the product** (FR-006). A credential that is really dead is still caught one step earlier: the stream poll's 401 triggers renewal, and the kiosk's renewer classifies the answer (ADR-0133, spec 051's `NotAuthorizedScreen`). The behaviour that is lost is the wall-level *"This display's access was refused"* message, which in practice was also shown for hook outages, where it was wrong. The owner's issue names this removal ("This also lets `wallCredential.ts`, `useWallCredential.ts` and the `credentialGeneration` remount key go").

---

## 6. Phase 4a colour: RED

Behaviour-changing. Each new-behaviour test is observed failing before the implementation (ADR-0139). tasks.md lists every test with its expected red reason. In short:

- *reads Reconnecting… on a 401*: today `Unable to find an element with the text: Reconnecting…`, because the tile reads *Access refused*.
- *second POST after the first step*: today `expected 1 to be 2`.
- *onRefused not called on a 401*: today it is called once with `'unauthorized'`.
- *e2e, a single tile refused once recovers*: today that tile stays on *Access refused*, so `toHaveCount(0)` on "Access refused" times out.

The 403 path, the transient ladder, frame capture's fast fail, the kiosk wall-credential unit suites and the e2e *mixed* case are **characterisation**. They pass today and must pass unmodified afterwards.

---

## 7. Latency budget (§IV)

**N/A for all six legs.** The brief names this "recovery behaviour of the SFU → kiosk decode leg". That leg (≤ 120 ms) measures a live session's receive-to-decoded time and starts only once a session exists. A refused POST never produces one, and once a session is live, nothing about it changes. No new per-frame or per-event work is added. The added code is a type check inside a rejection handler. Per #2157's owner decision, `useWhepSession` sits on spec 002 FR-013's 3 s click-to-first-frame path, not on a §IV leg.

**Recovery time is bounded** where it was unbounded. After the cause clears, a tile is admitted at its next attempt: ≤ 18 s (the 15 s cap + 20% jitter), plus FR-013's first frame. That fits inside ADR-0133's rule that a ceiling above ~60 s breaks the two-minute recovery promise. Phase 5 records the figure (§4 step 3).

---

## 8. Why no ADR, and what this supersedes

**No new architecture.** The change applies an accepted rule to one more path. **ADR-0133** decided that a failure is classified by the cause the server reports, that "anything unrecognised is **recoverable**", and that a recoverable failure retries unattended under a ceiling. Through MediaMTX 1.21.0 every hook cause is unrecognisable (§1 c), so the 401 is recoverable under that rule. Retry justification under ADR-0143: the hook refuses before MediaMTX creates a session, so a refused POST leaves nothing to duplicate, and the ladder is the one spec 011 already runs for network failures. The hook, its rate limit (spec 208), its fab check (ADR-0161) and MediaMTX's configuration are all untouched.

**It supersedes two owner decisions, and the authority for that is recorded here, not assumed:**

- **#2565** (owner, 2026-10-08): *"never retry a WHEP refusal; it's terminal … The operator must act; no automatic retry attempt."* That decision was taken knowing that MediaMTX flattens every cause to 401 (#2565's own body says so).
- **Spec 439** constraint (owner decisions 2026-10-21 and 2026-10-22): *"tiles never re-enter a retry ladder on 401"*.

The authority is **#3302 itself**. The owner filed it and labelled it `agent:ready` (2026-12-10 06:46). Its *Suggested fix* says "On 401, renew the session and retry on the existing (capped) backoff ladder", and its *Failure scenario* names the cases those decisions left dark. Under ADR-0144, `agent:ready` is the owner's "what to build" decision. **One gap**: the issue's mechanism, "only 403 terminal", assumes genuine refusals arrive as 403, and they do not (§1 e). The owner's evident intent was that genuine refusals stay terminal and transient ones recover. That intent is met by a different mechanism (the stream read, §1), with one residual case (R1). If the orchestrator or the owner does not accept the enrolment as superseding #2565, **this is a blocked outcome for an owner decision**, not an ADR.

---

## 9. Out of scope

- **Deleting** `wallCredential.ts`, `useWallCredential.ts`, `WallCredentialNotice.tsx`, `renewalAnswer.ts`'s wall use and the `credentialGeneration` remount key. After FR-006 that code is unreachable, so removing it is behaviour-preserving. That is a refactor, **#3331**, to be enrolled after this lands. Its unit suites stay green in the meantime because they drive the machinery directly.
- Narrowing `onRefused`'s `kind` type to `'forbidden'`. This is the same refactor and goes in #3331.
- Any change to `WhepClient`, the authorize hook, the rate limiter, MediaMTX's version or `mediamtx.yml`.
- Making the browser able to tell a refusal from an outage, for example a MediaMTX that forwards the hook's status. That is option (d) in #2565 and would be a decision of its own.
- #2157's restructuring of the state machine.
