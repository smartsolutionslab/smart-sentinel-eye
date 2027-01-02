# Spec 543: A role decides what an account may do

**Status**: approved by the owner on 2027-01-02
**Issue**: [#2487](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/2487)
**Lane**: supervised. **Phase 4a colour**: red (new behaviour).
**Governing decisions**: ADR-0217; constitution §VIII; ADR-0134, 0168, 0179, 0181
**Latency budget**: none. Sign-in is off every leg, and no endpoint check changes.

## Problem

Everyone who signs in to the console may do everything. Measured on 2027-01-02 with Keycloak 26.6.4 and the current
realm file: all 12 seeded accounts, the four wall accounts included, get a token that may edit cameras. The roles
`user` and `admin` exist, but nothing reads them. So a shift operator can enrol devices and read camera addresses with
their credentials, and a wall account's password opens a console that can change the wall.

ADR-0217 decided who may do what. Nothing of it is built.

## What is already there

- Every endpoint a signed-in person uses checks a scope, and what belongs to a fab is checked against the account's fabs.
  Neither changes.
- Keycloak can bind a scope to roles. It then leaves the scope out of the token of an account without such a role. ADR-0217
  lists what was measured.
- The console hides a page whose read scope is missing and answers its address with "Not available to your account".
- Two write actions already ask for their scope and hide without it: editing an overlay from the layout editor, and
  promoting a held event type. All other buttons show for everybody.

## The three levels (ADR-0217)

| May | `user` | `operator` | `admin` |
|---|---|---|---|
| See cameras, streams, layouts, walls, overlays, variables | yes | yes | yes |
| See rules, events and the audit trail | – | yes | yes |
| Change layouts, walls, overlays, variables, rules | – | yes | yes |
| Change cameras, read their full address, change event types, event sources, webhooks | – | – | yes |
| See and manage device and kiosk clients | – | – | yes |

## User Scenarios & Testing

**US1 (P1): an operator cannot reach what an admin manages.** As the person responsible for a plant, I want an
operator's sign-in to end at what the walls show, so that a shared or stolen shift password does not open the cameras.

```gherkin
Scenario: An operator runs the wall
  Given an account with the role operator
  When it publishes a layout, switches a wall's scene, sets a variable or publishes a rule
  Then each of them succeeds

Scenario: An operator tries an admin's work
  Given an account with the role operator
  When it registers a camera, reads a camera's full address, registers a webhook integration or enrols a device
  Then each of them is refused with 403

Scenario: An admin does both
  Given an account with the role admin
  When it registers a camera and publishes a layout
  Then both succeed

Scenario: An operator asks for more by name
  Given an account with the role operator
  When its sign-in names the scope for changing cameras
  Then the sign-in succeeds, and the token does not hold that scope
```

**US2 (P1): an account without a role can only look.** As the person responsible for a plant, I want a new account and a
wall account to change nothing in the console, so that access is given on purpose.

```gherkin
Scenario: A wall account signs in to the console
  Given a wall account
  When it signs in to the console and tries to change a layout
  Then it is refused with 403

Scenario: A running wall session asks silently for a console token
  Given a screen that is signed in as a wall display
  When a console token is requested in its session without a new sign-in
  Then that token holds no scope for changing layouts, overlays, variables, rules or cameras

Scenario: A new account
  Given an account created without naming a role
  When it signs in to the console
  Then it sees cameras, layouts, walls, overlays and variables
  And it does not see rules, event types or the audit trail

Scenario: The wall itself
  Given a wall display
  When it signs in and shows its wall
  Then it shows the same as before this change
```

**US3 (P1): machines keep working.** As an operator, I want devices, kiosks and webhooks to be unaffected, because they have
no role and nobody would notice until events stop.

```gherkin
Scenario: A webhook delivers
  Given a registered webhook integration that signs in with its own client
  When it delivers an event
  Then the event is accepted

Scenario: A device and a kiosk that were enrolled at run time
  Given a device client and a kiosk client enrolled through the product
  When each of them gets a token
  Then it holds the same scopes as before this change

Scenario: The scenario simulator seeds its data
  Given the simulator's service account
  When it registers cameras and publishes layouts, overlays and rules
  Then each of them succeeds
```

**US4 (P2): the console offers only what works.** As an operator, I want to see only the actions I may use, so that I
do not fill in a form that is refused at the end.

```gherkin
Scenario: An operator looks at cameras
  Given an account with the role operator
  When it opens the cameras page and a camera's page
  Then it sees the cameras, and no action for registering, renaming, retiring or changing an address

Scenario: An account that can only look
  Given an account with the role user only
  When it opens layouts, walls, overlays and system variables
  Then it sees the content, and no action that changes anything

Scenario: A role is taken away while the console is open
  Given an operator with the console open
  When the role is removed and the session renews its token
  Then the actions disappear without a new sign-in
  And a change started before that is refused and says so
```

**US5 (P2): a gap in the mapping is noticed.** As a developer, I want a new scope without a decided role to fail a test,
because Keycloak reports nothing.

```gherkin
Scenario: Someone adds a scope and names no role
  Given a scope in the catalogue that is neither bound to a role nor a named exception
  When the architecture tests run
  Then one fails and names the scope

Scenario: A service account lacks the role for a scope its client lists
  Given a client with a service account that lists a bound scope
  When that account has none of the scope's roles
  Then an architecture test fails and names the client and the scope
```

## Requirements

- **FR-001** An account gets each scope of the catalogue exactly when one of its roles allows it by the table above and the
  client it signs in to grants it.
- **FR-002** The realm has the roles `user`, `operator` and `admin`. An account created without naming a role has `user` only.
- **FR-003** `sse.events.write`, `sse.events.publish` and `sse.identity.revocations.read` depend on the client alone.
  These, and the five read scopes of the table's first row, are the only ones without a role.
- **FR-004** Tokens of devices, kiosks and webhook integrations enrolled at run time hold the same scopes as before.
- **FR-005** Every service account in the realm file gets the same scopes as before.
- **FR-006** The tokens that `kiosk-web` and `kiosk-wall` hand out hold the same scopes as before, for every seeded account.
- **FR-007** The seeded account `operator` and the five seeded `op-*` accounts have `operator`. The two seeded admins keep
  `admin`. The four wall accounts have neither.
- **FR-008** Removing a role takes effect when the session's token is next renewed, and not later than the access token's
  lifetime.
- **FR-009** The console shows an action that changes something, or that opens a form for it, only to a session that holds
  the scope the action needs.
- **FR-010** A page that loses its actions stays usable: its content, its empty state and its headings do not point to an
  action that is not there.
- **FR-011** The console decides by the scopes of the session, never by the role. The server stays the authority.
- **FR-012** An architecture test fails for a catalogued scope that has neither a role nor an entry in the exceptions of
  FR-003, and for a role binding that names a scope or a role that does not exist.
- **FR-013** An architecture test fails when a service account lacks the role for a scope its client lists.
- **FR-014** A test that does an admin's work signs in as an admin of the fab it needs. No test is deleted, skipped or
  loosened, and a test about fab scoping still proves the fab check and not a missing scope.

## Success Criteria

- **SC-001** On a fresh stack, a token for the console holds 21 scopes for `admin`, 13 for `operator` and 6 for a wall
  account (the five read scopes and `sse.events.write`).
- **SC-002** On the real stack, one request per row and role of the table answers as the table says: accepted, or 403.
- **SC-003** In a browser, the same three accounts see the pages and actions of US4, and no action they are shown
  answers 403.
- **SC-004** All integration and browser tests are green on a fresh stack, with the same number of tests or more.
- **SC-005** Each guard of FR-012 and FR-013 has been seen failing on a deliberately wrong realm.

## Assumptions

- An action the session may not use is **hidden**, not shown greyed out. The two existing ones already work that way.
- The names in the user interface do not change, and no page shows the account's role.
- Roles are assigned in Keycloak's own administration. The product gets no page for it.
- Both seeded admins belong to Munich. Tests that do an admin's work in another fab need further seeded admins. They follow
  the same password rules as the twelve accounts of today.
- `sse.audit.read` also allows looking up one account by its exact name, in any fab. An operator keeps that.
- Nothing has to be migrated. There is no production realm, and a persistent development stack drops its Keycloak volume. One
  that keeps it behaves as before this change, which the developer documentation has to say.

## Out of scope

- Keeping accounts without a role from sending a manual event. The webhook and kiosk clients need the same scope and have
  no role (ADR-0217, residual).
- A different role per fab. A role applies in all of an account's fabs (ADR-0217, residual).
- Separate scopes for switching a wall and for editing it.
- The separate origins of ADR-0205, and the production realm (#2878).
- `sse.streams.write`, which no endpoint needs. It is bound to `admin` like the table says and not removed.
