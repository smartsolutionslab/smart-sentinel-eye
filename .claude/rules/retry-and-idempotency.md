---
paths:
  - "src/*/Api/**/*.cs"
  - "src/*/Infrastructure/**/*.cs"
  - "src/ServiceDefaults/**/*.cs"
  - "src/ScenarioSimulator/**/*.cs"
---

# A retried `POST` must not apply twice

Two mechanisms; neither replaces the other.

**Outgoing calls (ADR-0143).** The standard resilience handler retries only idempotent methods,
so `POST` and `PATCH` get one attempt. A client whose non-idempotent calls are idempotent in
fact opts back in with `RetryEveryMethod()` **and says why at the call site**.

**Incoming calls (ADR-0142).** With an `Idempotency-Key` header the operation applies at most
once and the same key returns the same answer. Without the header nothing changes, including
the 409 for a genuine duplicate.

- Wire it with `IdempotencyHeaders.TryRead`, `IdempotentRequest.ExecuteCreateAsync` (or
  `ExecuteAsync` when the answer is more than an identifier), an `IdempotencyStore<TDbContext>`
  registration, and `IdempotencyKeyTable.Create` in a migration.
- **The scope holds the authenticated caller, the resolved fab and a request fingerprint.**
  Callers invent keys, so `"1"` will collide; scoped on the string alone, the second caller
  gets the first caller's resource. Reuse for a different fab or body answers
  `422 IDEMPOTENCY_KEY_REUSED`.
- Every create and rotation takes a key except `POST /webhook-integrations`: its bearer token
  is stored only as a hash, so a replay could not return it. A new create takes one.
