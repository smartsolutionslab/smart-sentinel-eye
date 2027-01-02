---
paths:
  - "src/**/*.cs"
  - "tests/**/*.cs"
---

# C# conventions

*Advisory* marks a rule the build does not fail on. A review still raises it.

## Types and names

- **Value objects are hand-written**: `IValueObject<T>`, private constructor, `.From(...)`
  validating with `Ensure.That(...)` (ADR-0038, ADR-0046, ADR-0066).
- **IDs** are Guid v7 in a typed record with the `Identifier` suffix: `CameraIdentifier`
  (ADR-0039, ADR-0090). A property or variable is named after the noun: `Owner`, not
  `OwnerIdentifier` (ADR-0094).
- **No abbreviations**: `Repository`, not `Repo` (ADR-0091). Repository injections are plural:
  `ICameraRepository cameras`.
- **Cases of one concept** are a `closed record` with nested sealed cases. A `union` is only
  for in-process results whose cases already exist as types. Read both with a `switch`
  expression without a `_` arm (ADR-0212).
- **Folders**: Domain per aggregate, with `Events/` (ADR-0092). Application per message kind,
  `Commands/`, `Queries/`, `EventHandlers/`, `DTOs/`, each with `Handlers/` and paired
  `*Errors.cs` (ADR-0093).

## Errors, nulls, async

- **Argument guards**: `Ensure.That(x).IsNotNull()`, never `ThrowIfNull` or a bare
  `throw new ArgumentException`. AppHost, generated migrations and parse errors are exempt
  (ADR-0105).
- **Expected failures**: `Result<T, Error>` with `ApiError(Code, Message, HttpStatusCode)`
  (ADR-0047, ADR-0089).
- **Nullable reference types are on everywhere** (ADR-0141). In Domain and Application prefer
  `Option<T>` to a nullable *parameter*. Nullable properties stay: EF does not map
  `Option<T>`. Infrastructure and Api keep nullable parameters. *Advisory*; 68 nullable
  parameters on 2027-01-01, so re-measure before claiming it holds:
  `grep -rnE '\([^)]*[A-Za-z]+\? [a-z][A-Za-z]*[,)]' --include=*.cs src/*/Domain src/*/Application | grep -v obj/ | wc -l`
- **`CancellationToken`** is the last parameter of every async method. No `ConfigureAwait`
  (ADR-0049).

## Persistence and wiring

- **Optimistic concurrency in two layers**: `If-Match` with the expected version across
  requests, the EF token inside the transaction. No retry on conflict (ADR-0043, ADR-0113).
- **Registrations** live in `Add<Context>Infrastructure` and `Add<Context>Api` (ADR-0051).

## Handlers and DTOs

- **A handler that reads two or more fields deconstructs its input** in the first statement
  after the guard, and discards what it does not use:

  ```csharp
  Ensure.That(message).IsNotNull();
  var (name, value, _, causingEventIdentifier, _) = message;
  ```

  Deconstruction binds by position, so swapping two fields of the same type compiles and is
  wrong. `HandlerDeconstructionTests` fails when a local carries another field's name.
- **Models become DTOs through `To<Name>Dto()`** in a `<Model>Mappings` class in
  `Application/DTOs/`. Inside an EF `Select` use the `To<Name>DtoExpression()` form, because
  EF cannot translate a method call. Mappings are pure; handlers do not build DTOs.

## Style

- **`var` wherever it compiles.** Write the type only where `var` cannot express it.
- **Collections**: explicit type and collection expression, `List<Camera> cameras = [];`.
  Constructor arguments go in `with(...)`:
  `HashSet<string> seen = [with(StringComparer.Ordinal)];`. End a query in `.ToList()` or
  `.ToArray()`, not in a spread.
- **An `if` reads like a sentence**: at most one `&&` or `||`, or one call with a telling name.

  ```csharp
  // not: if (camera.RetiredAt is null && camera.LastSeenAt < limit && !camera.IsMuted)
  if (camera.NeedsAttention(limit))
  {
      Alert(camera);
  }
  ```

  Put it on the object when it needs only that object's data, in an extension method when the
  type is not ours or the question is not the domain's, in a local function, private method or
  `bool` local when one place needs it. The name states the fact (`IsRetired`,
  `CanBePublished`), not the check (`CheckStatus`, `IsNotNullAndActive`), and is not negated.
  An extracted null check carries `[NotNullWhen]`, never a `!` at the call. *Advisory*; lines
  that broke it on 2027-01-02: 29, without conditions that wrap:
  `grep -rnE '\bif \(.*(&&|\|\|).*(&&|\|\|)' --include=*.cs src | grep -vE '/obj/|/bin/' | wc -l`
- **Private fields have no underscore**; assign with `this.gate = gate;`. *Advisory* (IDE1006).
- **Chain calls on one receiver** (`services.AddScoped<A>().AddScoped<B>();`). When a signature
  or call wraps, every parameter gets its own line. Hoist a multi-line `new Command(...)` into
  a local first. *Advisory*.
- **Size limits**, *advisory* (ADR-0084): 300 lines per file, 30 per method, 4 parameters,
  complexity 10, depth 3.
- **Comments** name no spec, task or issue (`CLAUDE.md`). *Advisory*; 2569 lines broke this on
  2027-01-01:
  `grep -rnE "(spec [0-9]{3}|\bT[0-9]{3}\b|#[0-9]{4})" --include=*.cs --include=*.ts --include=*.tsx src apps | grep -vE "node_modules|/obj/|/bin/" | grep -E "//|^\S+:[0-9]+:\s*\*" | wc -l`
- **Logging**: `[LoggerMessage]` source generation, structured fields (ADR-0050).

## Tests

- xUnit, Shouldly, Moq, hand-written fakes and builders; no AutoFixture. Names are sentences
  with underscores (ADR-0052, ADR-0053, ADR-0054).
- Shared fakes live in `tests/Tests.Common/Fakes`: `FakeClock`, `ManualTimeProvider` (timers included),
  `CapturingLogger`. Write a private one only when these do not fit. *Advisory*.
- Integration tests run on the real stack through `AspireFixture`, no Testcontainers (ADR-0103).
- Wait for a condition, never for a count or a fixed delay (ADR-0150).
- Coverage gates: Domain 90 %, Application 80 %, Shared 90 % (ADR-0065).
