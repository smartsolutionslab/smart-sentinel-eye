# ADR-0217: A role decides which scopes an account gets

**Status:** **Accepted** by the owner on 2027-01-02, on PR #3854. Not built yet: issue 2487.
**Date:** 2027-01-02
**Amends:** ADR-0000 row 023 (as amended by ADR-0130: no `operator` role exists)
**Relates to:** ADR-0074, ADR-0134, ADR-0160, ADR-0168, ADR-0179, ADR-0183, ADR-0205, issues 2487 and 2878

## Context

Every endpoint checks a scope, and the fab guard checks the plant. But a scope is granted by the **client**, so everyone
who signs in to the console gets the same 21 scopes. The realm has the roles `user` and `admin`, and nothing reads them.

**Measured** on Keycloak 26.6.4 with the current realm file: all 12 seeded accounts, the four wall accounts included,
get a console token that may edit cameras. A wall account does not even have to sign in again for it: its running
session gets such a token silently. ADR-0205 closes that silent route, but not a direct sign-in.

So a shift operator can enrol devices and read camera addresses with their credentials (ADR-0179), and the read-only
wall of ADR-0134 holds only as long as nobody uses a wall account's password at the console.

## Decision

**1. Three levels.** An account without a further role can only look. That is what a new account gets.

| Scopes | `user` (every account) | `operator` (new) | `admin` |
|---|---|---|---|
| Read cameras, streams, layouts, overlays, variables | yes | yes | yes |
| Read rules, events and the audit trail | – | yes | yes |
| Write layouts, overlays, variables, rules | – | yes | yes |
| Write cameras, streams, event types, webhooks | – | – | yes |
| Read and write device and kiosk clients | – | – | yes |

The line between the last two: an operator decides **what the walls show**, an admin decides **what is connected and
who may connect**. Switching a wall's scene needs `sse.layouts.write`, so an operator without it could not run a wall.

**2. Keycloak applies it.** The realm file binds each scope below the first row to its roles (`scopeMappings`). Keycloak
then leaves the scope out of the token of an account that lacks the role. The clients, the API checks and the
console's navigation (ADR-0168) stay as they are: they already go by the scopes in the token.

**3. `sse.events.write` stays bound to the client.** Enrolled kiosks and webhook integrations hold it, and their service
accounts have no role. Binding it would stop webhook deliveries.

**4. Accounts.** Seeded `op-*` accounts and `operator` get `operator`. Wall accounts keep `user`. The service accounts of
`integration-test-admin` and `scenario-simulator` get `admin`, because Keycloak applies the rule to them too.

**5. A test on the realm file** fails when a scope has neither a role nor a named exception, or when a service account
lacks the role for a scope its client lists. Keycloak drops such a scope without an error.

Latency budget: **N/A.** Sign-in is off every §IV leg, and no endpoint check changes.

## What was measured

A throwaway Keycloak 26.6.4 imported a copy of the realm file with exactly this mapping.

| Case | Result |
|---|---|
| Console, `wall-munich` or an account with `user` only | the five read scopes and `sse.events.write` |
| Console, `operator` | 13 scopes, none of the admin ones |
| Console, `admin` | all 21, as today |
| `operator` asks for `sse.cameras.write` by name | sign-in works, the scope is not in the token |
| Silent console token from a wall session | the same six as the first row |
| Role removed, then the token refreshed | the operator scopes are gone; granted again, they return |
| `scenario-simulator` and `integration-test-admin` **without** a role | they lose every bound scope |
| The same two with `admin` | unchanged from today |
| A client shaped like an enrolled kiosk | unchanged, because `sse.events.write` is not bound |

**Not measured:** the APIs, the console and the test suites against such a realm.

## Consequences

- **Positive:** a stolen or shared operator or wall password no longer reaches cameras, webhooks or device clients.
- **Positive:** no service changes, and there is still one place that says what a token may do.
- **Negative:** the console shows buttons that answer 403 for some accounts. Navigation hides whole pages, but only two
  write actions are hidden by scope today. The console has to hide the others in the same feature.
- **Negative:** integration and browser tests that sign in as an operator and do an admin's work need another account.
- **Negative:** a removed role takes effect at the next token refresh, up to 25 minutes later in the console.
- **Neutral:** the realm file reaches only a fresh import. A persistent development stack must drop its Keycloak volume.
- **Residual:** any account, a wall account included, can still send a manual event, and an event can trigger a rule that
  switches a wall. Closing this needs a role for the runtime clients, in Identity and for clients that already exist.
- **Residual:** a role applies in all of an account's fabs. Operator in Munich and admin in Dresden needs two accounts.
- **Residual:** whoever can assign roles can make an admin. The `identity-admin` service account can (measured). It can
  already manage every account today, so this adds no new reach, but its secret matters just as much.

## Alternatives considered

- **One console client per role.** Does not restrict anyone on its own: an operator can sign in through the admin client.
  It would also need a rule on who may use which client, and the same console deployed twice.
- **Put the roles in the token and check them in every API.** Two systems would decide the same question, and all nine
  services change. ADR-0168 already goes by scopes.
- **Finer scopes first**, for example one for switching a wall and one for editing it. Useful later. Without a role
  binding it separates nobody, because every account would get both.
- **Leave it until the first production deployment.** Nothing is exposed today. But accounts, tests and the console grow
  around "everyone may do everything", so the change gets larger.

## What the owner decided

1. **These three levels are right.** The original row 023 also had `viewer` and `kiosk`. Here `user` is
   the viewer, and a kiosk is already told apart by its client.
2. **Operators may write rules.** Specs 013 and 241 describe operators doing it, and a rule only acts on
   what operators are in charge of anyway: a variable, an overlay highlight or a wall's scene.
3. **Operators may read the audit trail.** Spec 009 describes an operator who looks up why a wall
   showed a wrong value. Against it: the trail shows who did what, which is information about colleagues.

## Checklist

- [x] Changes a locked decision? Row 023; its text and the two reviewer briefs that describe a new scope are corrected
      in the same change.
