# Verification 543: A role decides what an account may do

## Slice 1: the console shows only what the session may do

**Phase**: 5 and 6 · **Tasks**: T014, T015 · **Date**: 2027-01-02

### What was observed

The real console with both remotes ran on its dev servers against a real Keycloak 26.6.4. That Keycloak already had the
role bindings of slice 3, so the narrow tokens were real ones and not made up. The services were a stand-in that
answers every list with one row and refuses every change with the 403 the services send.

Each account signed in through Keycloak and opened every page:

| | `wall-munich` | `operator` | `admin` |
|---|---|---|---|
| Scopes in the session | 6 | 13 | 21 |
| Cameras | content, no action | content, no action | register, rename, correct the address, retire |
| Layouts, walls, a wall's page | content, no action | all actions | all actions |
| Overlays | content, no action | all actions | all actions |
| `/overlays/new` and a draft's edit address | Not available to your account | the form | the form |
| System variables | values, no input, no action | all actions | all actions |
| Rules | Not available | all actions | all actions |
| Event types | Not available | content, no action | Promote |

**A role is taken away while a dialog is open.** `admin` typed a new name into *Rename camera*. Then the role was removed
in Keycloak:

```
token grant_type=authorization_code 200 expires 85 scopes 21
token grant_type=refresh_token 200 expires 85 scopes 6
actions gone after 24s
dialog open 1 typed Line-1-North
alert: This action needs the scope 'sse.cameras.write', which the caller was not granted.
after close, focus on H1:Line-1-Entrance
```

The token lifetime was shortened to 85 seconds for this. In the realm file it is 25 minutes, so an action can stay
visible that long. The server refuses it as soon as the token is renewed.

**Latency:** N/A, console pages are off every leg.

### Counter-checks

- The new tests for a session that only reads failed before the change, each on the action that was still there.
- With the scopes of layouts and overlays swapped on purpose, 11 of 19 tests fail. Before the review none did.
- The test that an open overlay form survives a lost scope passed at first even without the code it tests, because the
  test's session did not report a change. It now does, and the test fails without that code.

### Reviews

The frontend review found nothing that blocks. All its points are fixed, the ones about behaviour with a failing test
first:

- Focus fell to the body when a question or a form closed after its button had gone with the scope.
- A system variable's value being typed vanished without a word.
- The two overlay form addresses shared one open form.
- The tests did not fix which write scope a page asks for.
- A sentence about a change the session cannot make, a misleading line in the frontend rules, two comments.

Then both roles were taken away again in the real console, each time with something open:

```
admin /cameras Register camera -> open 1, after Escape focus on H1:Cameras
admin /cameras/11111111-... Retire camera -> open 1, after Escape focus on H1:Line-1-Entrance
operator /system-variables New variable -> open 1, after Escape focus on H1:System variables
operator /layouts More actions, Archive -> open 1, after Escape focus on H1:Layouts
operator /overlays Archive -> open 1, after Escape focus on H1:Overlays
operator /walls New wall -> open 1, after Escape focus on H1:Walls
operator /system-variables typing -> value 91, focus INPUT, alert: This action needs the scope '...'
```

On *Rules* the whole page goes, with an open form, and says "Not available to your account". The role `operator` also
carries the right to read rules, and the console already took away a page that may no longer be read.

The security review found nothing in the code of this slice. Its points on slices 2 and 3 are in the task list: the
guards count roles that come from a group, a composite or the default role, and they go through the clients. One point
is open for the owner: taking `sse.events.write` from the two browser clients would keep people from sending a manual
event without touching the webhook and kiosk clients. It changes ADR-0217 and is not part of this feature.

### Not covered

The real services. No endpoint changed, and the browser suite of CI runs the console against them with full scopes.

## Slice 2: roles and accounts exist, and the tests use them

**Phase**: 5 and 6 · **Tasks**: T025, T026 · **Date**: 2027-01-02

### What was observed

The realm file of `develop` and the one of this slice were each imported into a real Keycloak 26.6.4. All 16 accounts
signed in to both, as far as they exist there, and the scopes in their tokens were compared:

```
wall-munich                            21 sse scopes  munich          roles user, offline_access  same as before
admin                                  21 sse scopes  munich          roles user, admin           same as before
operator                               21 sse scopes  munich          roles user, operator        same as before
op-multi@smart-sentinel-eye.test       21 sse scopes  dresden,munich  roles user, operator        same as before
admin@dresden.test                     21 sse scopes  dresden         roles user, admin           new account
admin-multi@smart-sentinel-eye.test    21 sse scopes  dresden,munich  roles user, admin           new account
admin@berlin.test                      21 sse scopes  berlin          roles user, admin           new account
admin@hamburg.test                     21 sse scopes  hamburg         roles user, admin           new account
signed in 16 of 16 | unchanged 12
```

(The other eight are the remaining wall, operator and admin accounts, all "same as before".) The service accounts of
six clients, among them the two that now have `admin`, hold the same scopes as before too. Two clients take no secret
and were not asked; their entries in the file have not changed.

**Latency:** N/A, sign-in is off every leg.

**The integration tests on today's accounts.** With the new tests and the old realm file, 92 of the 93 tests of the eight
classes that now require a reason for a refusal, or look at the roles, are green. The one that is red asks for the new
role.

**The whole suite with the bindings of slice 3 on top.** This is not what CI runs. It shows today which test would break
there. 1780 of 1791 tests pass. Ten of the other eleven fail in this local environment on `develop` too (a stand-in MQTT
broker, stricter service checks in development mode). The eleventh is `ConsoleScopeGrantIntegrationTests`, which states
what an operator holds and changes in slice 3 (T028).

An earlier run also had `DeadLetterDepthReadinessTests` red: a `WallSceneSwitchRequestedV1` was on the dead letter queue.
The last run, with the same bindings, was green. The likely cause is `RuleSwitchesAWallIntegrationTests`, which lets a
manual switch and a rule's switch race for one wall: the code puts a request that loses that race on this queue on
purpose. The exception itself was not seen, because the service logs of that run were not kept.

**CI on the accounts as they are:** all four integration shards and all four browser shards are green on the first
head of #3881. The browser tests were not run locally.

### Reviews

The code review asked of every changed file whether a refusal names its reason. All points are fixed unless stated:

- One test still registered a webhook integration as an operator. The suite run with the bindings of slice 3 found the
  same test on its own.
- One test sent a rotation for another fab and did not look at the answer. It now requires `WEBHOOK_CLIENT_NOT_FOUND`.
- Three tests that only read, and the listing over two fabs, are an operator's again.
- No browser test had an operator publish a layout any more. The tests in `layouts.spec.ts` and the click-to-first-frame
  measurement now let an admin register the camera in a browser session of its own, and the operator does the rest.
- **Not changed here:** the browser tests that create a wall or a rule that switches it stay with the admin. An operator
  doing both is part of `console-roles.spec.ts` in slice 3 (T028). Over HTTP the integration tests cover it today.

The security review found that nobody gets more than before. Its two points on the new guard are fixed, each with a
realm that is wrong on purpose:

- A role that new accounts get through a default group was not seen.
- The right to manage users was not seen. Whoever has it can give itself the role `admin`.

One older point stays open for #2878: `aspire publish` mounts the development realm, with its accounts and the fixed
secrets of three test clients.
