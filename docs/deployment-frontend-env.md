# Frontend deployment environment contract

Spec 011 (`specs/011-frontend-247-resilience/contracts/resilience-interfaces.md` §6).

Both SPAs (`management-web`, `kiosk-web`) are static Vite builds. Every
runtime origin they need is injected at build time via `VITE_*`
variables. **A production build without a required variable fails, and a
bundle that lacks one anyway throws at module load** — a deliberate guard (FR-010) against
bundles that silently fall back to `localhost` or same-origin and
malfunction only at runtime on the fab floor.

| Variable                          | Consumed by                                         | Dev default                         | Production                                                                                                                    |
| --------------------------------- | --------------------------------------------------- | ----------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- |
| `VITE_API_GATEWAY_URL`            | `apps/shared/src/api/gateway.ts`                    | same-origin (unit tests, previews)  | **required** — the API base: `/api` for `management-web` on the one origin (below); the public gateway origin for `kiosk-web` |
| `VITE_KEYCLOAK_URL`               | `apps/*/src/app/auth.ts`                            | `http://localhost:8080`             | **required** — Keycloak origin; MUST match the issuer the services validate                                                   |
| `VITE_LAYOUT_HUB_URL`             | `apps/shared/src/realtime/hubUrl.ts`                | `/hubs/layouts` (Vite dev proxy)    | **required** — absolute LayoutLifecycle hub URL; the dev-only Vite `/hubs` proxy does not exist in production                 |
| `VITE_CAMERAS_REMOTE_URL`         | `apps/management-web/src/app/navigation/remotes.ts` | `/remotes/cameras` (Aspire)         | **required** — where the cameras remote is served (spec 316); on the one origin, the relative path `/remotes/cameras`         |
| `VITE_EVENT_INGESTION_REMOTE_URL` | `apps/management-web/src/app/navigation/remotes.ts` | `/remotes/event-ingestion` (Aspire) | **required** — where the event-ingestion remote is served (issue #2780); on the one origin, `/remotes/event-ingestion`        |

"Production" means `import.meta.env.PROD === true`, i.e. any `vite build`.

## Dev (Aspire)

Aspire's AppHost injects `VITE_API_GATEWAY_URL`, `VITE_KEYCLOAK_URL`
and both remote URLs into `management-web`'s Vite dev server, and
`VITE_LAYOUT_HUB_URL` (`layout-composition`'s address plus
`/hubs/layouts`) into `management-web` and both kiosk instances, so the
browser reaches the hub directly and the console's wall page gets live
updates at its own port (the one origin is admitted too, but sign-in there is
blocked by #3267). Only the kiosks keep a Vite `/hubs` proxy, as the
fallback when that variable is unset. No changes needed for local development.

## Prod (k3s / Helm)

The deploy layer must supply every required variable to the SPA build
step it applies to (`management-web` needs all five; `kiosk-web` needs
only the first three; a remote app's own build needs none of them — it
serves no API client and reaches no hub), or the Ingress must serve
`/hubs` on the app origin, in which case `VITE_LAYOUT_HUB_URL=/hubs/layouts`
is still set explicitly. `vite build` stops with the names of the
missing variables.

## One origin (spec 491, ADR-0192)

The operator console is reached at **one origin, the API gateway's**. The shell is `/`, the two federated remotes are
`/remotes/cameras/` and `/remotes/event-ingestion/`, and REST is `/api/<context>/...` (the `/api/<context>` prefix is removed before
the request reaches the service). The kiosk is `/kiosk/` and the wall display is `/wall/` (see below); Keycloak, the SignalR hub and WebRTC media stay direct.
The full path map and the gateway configuration are in `specs/491-gateway-single-origin-shell/contracts/gateway-paths.md` and
`specs/494-kiosk-wall-single-origin/contracts/kiosk-paths.md`.

- **The three variables above keep their guard**: unset in a production build still throws, naming the variable. Their one-origin
  values are `/api`, `/remotes/cameras` and `/remotes/event-ingestion`: explicit relative paths, not an absence.
- **Each remote is built with a Vite `base` equal to its prefix** (a constant in its `vite.config.ts`), so its entry file and every
  chunk resolve under `/remotes/<name>/`. A remote's own dev port therefore serves `/remotes/<name>/remoteEntry.js`, not
  `/remoteEntry.js`.
- **Dev:** run mode gives the gateway the fixed address `http://localhost:5180` and `Ui__Mode=Proxy`, so it proxies the three Vite dev
  servers, hot reload included. Opened directly at `:5173`, the shell's Vite dev server proxies `/api` and `/remotes/*` the same way
  (the gateway origin reaches it as `VITE_GATEWAY_PROXY_TARGET`, a dev-only alias; unset, there is no proxy).
- **Production bundles:** start the gateway with `Ui__Mode=Static` and `Ui__Static__ShellRoot`, `Ui__Static__CamerasRoot` and
  `Ui__Static__EventIngestionRoot` pointing at the three `vite build` output directories, plus `Ui__Static__KioskRoot` and
  `Ui__Static__WallRoot` for the two kiosk builds (five in all). It refuses to start if a root is missing or
  lacks its entry file (`index.html`, `remoteEntry.js`). Static files are served before the rate limiter and carry
  `X-Content-Type-Options: nosniff`. With no `Ui__Mode` the gateway serves no page, as before.
- **A page on another origin may call the gateway only if the gateway lists that origin**: `Cors:AllowedOrigins`, an array of exact
  origins (`Cors__AllowedOrigins__0`, ...). Unset admits none, which is right for the pages the gateway serves itself. The AppHost sets
  the Vite ports 5173-5175 in run mode.
- **A browser reload of `/system-variables` or `/event-ingestion/...`** shows the shell, not the REST route of the same name: when
  the UI is hosted, the bare REST routes answer only requests that are not page navigations (`Sec-Fetch-Dest` is not `document`).

### Gateway security headers (spec 499, ADR-0192)

With `Ui__Mode` set, every `text/html` response carries a `Content-Security-Policy` (enforced, in both modes) plus
`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy` and `Permissions-Policy`. Scripts and REST answers carry none.
The policy names the three origins the browser reaches directly, so each must be configured, and each must equal the origin of the
value the browser app is built with:

| Key                                           | Equals the origin of                                        |
| --------------------------------------------- | ----------------------------------------------------------- |
| `Ui__ContentSecurityPolicy__IdentityProvider` | `VITE_KEYCLOAK_URL`                                         |
| `Ui__ContentSecurityPolicy__LayoutHub`        | `VITE_LAYOUT_HUB_URL` (the hub also gets a `ws`/`wss` twin) |
| `Ui__ContentSecurityPolicy__Media`            | the WHEP base the stream API hands out                      |

The gateway refuses to start when one is missing, empty, relative, not `http`/`https`, or carries policy syntax (`;`, quotes, commas,
whitespace); a value with a path is reduced to `scheme://host[:port]`. Run mode wires all three from the same endpoint references the
apps are given. `Strict-Transport-Security` is deliberately absent: it waits for TLS at the deploy edge.

## The kiosk and the wall display (spec 494, ADR-0192)

One app, `kiosk-web`, is built twice and served from two paths of the gateway origin.

- **`/kiosk/`** is the kiosk; **`/wall/`** is the wall display. The base comes from `VITE_KIOSK_MODE`: `wall` (any case) gives
  `/wall/`, anything else `/kiosk/`. The same flag already picks the OIDC client (`kiosk-wall`, `offline_access`), so the path
  cannot disagree with the client. Build each with its own `--outDir`; a bundle built for one path does not run at the other.
- **`/kiosk` and `/wall`** without the slash redirect to the slashed path; a deep link such as `/kiosk/layouts/<id>` returns that
  app's `index.html`. Neither route carries a rate limit or a CORS policy, as the shell's does not.
- **Dev:** the fixed ports `:5174` and `:5175` still serve the apps and their root redirects to `/kiosk/` and `/wall/`. The way in
  is `http://localhost:5180/kiosk/` and `/wall/`. A deep link without the base on those ports is a 404. `:5174/kiosk` and `:5175/wall` without a trailing slash are also a 404 from Vite there; only the gateway redirects them.
- **The hub is cross-origin from the page**, so `layout-composition` must admit the page's origin: `LayoutHub:Cors:AllowedOrigins`
  is an array of exact origins (`LayoutHub__Cors__AllowedOrigins__0`, ...). Unset or empty admits none. A wildcard (`*`,
  `https://*.fab.example`) is refused at start, naming the key, because the policy allows credentials. The AppHost sets it in dev
  from the endpoints of `kiosk-web`, `kiosk-wall`, `management-web` and `api-gateway`; a production deployment lists its own origins. Only the hub
  path answers CORS.
- **Required gateway keys:** in static mode `Ui:Static:KioskRoot` and `Ui:Static:WallRoot` (each a directory containing
  `index.html`); in proxy mode `Ui:Proxy:Kiosk` and `Ui:Proxy:Wall`. A missing key stops the gateway at start, naming it.

## Signing in at the one origin (spec 496, ADR-0192)

- **Each browser client in the realm names the one origin.** `management-web`, `kiosk-web` and `kiosk-wall` list `http://localhost:5180/*` in
  `redirectUris` beside their own port. Their `webOrigins` is `["+"]`, which means "the origins of the explicit redirect URIs", so that entry is
  what admits the browser's token request from the one origin; the wildcard `http://localhost:*` contributes no origin. Without it sign-in returns
  to the app and then fails, the token request blocked by CORS: "Sign-in failed" in the console, a "Reconnecting" screen in the kiosk and the wall
  display. `WallClientDeclarationTests` and `e2e/one-origin-sign-in.spec.ts` guard it.
- **The realm file reaches only a fresh import** (ADR-0131). A persistent dev stack keeps its old realm and stays broken while looking healthy:
  drop its `keycloak-data` volume, or apply the change through the admin API, and say which you tested. CI boots fresh and is not affected.
