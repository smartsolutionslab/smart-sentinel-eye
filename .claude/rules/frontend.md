---
paths:
  - "apps/**/*.{ts,tsx}"
  - "e2e/**/*.ts"
---

# Frontend conventions

- **API clients** live in `apps/shared/src/api/*.api.ts` and use
  `gatewayBaseQuery('<context>/<group>')`, never a bare `fetchBaseQuery`: it attaches the
  bearer and routes through the gateway (ADR-0106). SignalR and WebRTC stay direct.
- **The access-token getter is registered during render**, never in a `useEffect`, which races
  the first query into a 401 (ADR-0080).
- **OIDC clients request `openid` alone**; only `kiosk-wall` adds `offline_access` (ADR-0181). The `sse.*` scopes are default client scopes, and
  asking for one the client does not hold fails the whole sign-in.
- **An action that changes something asks for its scope** with `useGrantedScope`, and is absent without it, never
  greyed out. Whoever offers the action asks; an open dialog or form does not ask again (ADR-0217).
- **A composite in `apps/shared` does not assume a Redux store** (ADR-0169).
- **UI**: Radix primitives, Tailwind with design tokens, React Hook Form + Zod (ADR-0077,
  ADR-0078, ADR-0079). Async outcomes stay inline, no toasts (ADR-0166).
- **An `if` reads like a sentence**: at most one `&&` or `||`, or one call or `const` with a
  telling name: `if (isInsideGrid(tile))`. A function in the module when several places ask, a
  local one when one does. The name states the fact (`isStale`, `canPublish`), not the check, and is
  not negated. *Advisory*; lines that broke it on 2027-01-02: 39, without conditions that wrap:
  `grep -rnE '\bif \(.*(&&|\|\|).*(&&|\|\|)' --include=*.ts --include=*.tsx apps | grep -vE 'node_modules|/dist/' | wc -l`
- **Relative imports carry no extension; exports are named** (ADR-0193).
- **Tests wait for a condition, never for a count** (ADR-0150). Find elements by role. e2e reuses
  the helpers in `e2e/support`, which are plain functions per surface (ADR-0162).
