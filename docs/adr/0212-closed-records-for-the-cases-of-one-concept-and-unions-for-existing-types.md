# ADR-0212: Closed records for the cases of one concept, unions for types that already exist

**Status:** **Accepted** by the owner on 2026-12-29
**Date:** 2026-12-29
**Supersedes:** —
**Superseded by:** —
**Amends:** ADR-0047 (when the compiler reports a missing case)
**Relates to:** ADR-0099, ADR-0142, ADR-0209

## Context

The backend models "one of these cases" as an `abstract record` with nested sealed cases, in 14 places outside the
error hierarchies. The compiler does not know that the list of cases is complete. So every `switch` over them needs a
`_` arm, twelve of these only throw, and two do nothing: a new rule effect without an arm would silently never be
published.

ADR-0047 says the compiler warns when a case has no arm. For an `abstract record` it does not.

C# 15, in use since ADR-0209 and without a preview setting, has two features for this. Tried on SDK 11.0.101 with this
repository's build settings:

| | `closed record` | `union` |
|---|---|---|
| Missing case in a `switch` expression | CS8509, an error in Release | CS8509, an error in Release |
| Missing case in a `switch` statement | nothing | nothing |
| Kind of type | a class, as today | a struct around one `object`; `default` holds no case |
| Cases | derived types in the same assembly | any existing types |
| System.Text.Json | as today | record cases can be written, not read back |
| EF Core 11 | as today | not mapped without a conversion |
| Wolverine | as today | routed as the union, not as the case |

## Decision

1. **The cases of one concept are a `closed record`** with nested sealed cases. It replaces `abstract record` in the
   14 hierarchies in Domain, Application and the simulator.
2. **A `union` is for an in-process result whose cases already exist as types of their own.** The first one is
   `IdempotencyReservation`.
3. **Neither is used in `Shared.Contracts` or in an HTTP DTO.** Those keep a kind and flat fields and are mapped at
   the edge. A `union` is not used on an aggregate or on a property EF maps either.
4. **Both are read with a `switch` expression without a `_` arm.** Only then does the compiler report a missing case.
5. **The error hierarchies stay as they are.** They share `ApiError` (ADR-0089), and nothing switches over all their
   cases. `Result<T, E>` and `Option<T>` stay as well.

## Consequences

**Positive**

- A new case fails the Release build at every place that has to handle it.
- The arms that only threw are gone, and so are the two that hid the omission.
- An idempotency reservation can no longer be "in progress" and carry a result.

**Negative**

- A test can no longer invent an extra case. Two tests did, to check the arm for an unknown case. They go together
  with that arm.
- `switch` statements stay unchecked. Nothing enforces decision 4; it is left to review.
- `default` of a `union` compiles and fails only when it is read.

## Alternatives Considered

- **`union` everywhere.** Rejected: the cases of one concept would need types of their own, and EF Core and the
  boundary test for primitives do not accept a union on an aggregate.
- **Keep `abstract record` and check the arms with an architecture test.** Rejected: the compiler does it at the right
  place and with the name of the case.
- **`closed` for the error hierarchies too.** Possible, with no gain today. It can follow when something switches over
  them.

## Checklist

- [x] Does this change a locked decision? It adds one. The backend briefs name it.
