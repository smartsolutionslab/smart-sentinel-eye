# Verification: The published stores keep their data (spec 527, #3328)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), plan §Phase 5 steps 1-5. **T009: PASS.**
- The manifest that publish mode emits differs from develop's in **exactly** `postgres.volumes` and `rabbitmq.volumes`. Each gains one
  entry, at `/var/lib/postgresql/data` and `/var/lib/rabbitmq`.
- The pinned images keep their data at exactly those paths.
- A Postgres row survives `docker rm -f` and a re-run on the same volume.
- **RabbitMQ behaves as the spec's Edge Case says**: the data survives a restart, is absent after a recreation without `--hostname`, and
  survives a recreation with a fixed `--hostname`.
- Two observations sharpen the Edge Case without contradicting it (*RabbitMQ: against the Edge Case*). One of them, a cookie-ownership
  trap, cost the first RabbitMQ attempt (*Deviations*).

| Step | Result | Decisive observation |
|---|---|---|
| 1. Manifest diff | **PASS** | After normalising the checkout directory name, `jq` finds exactly two resources whose value differs, `["postgres","rabbitmq"]`, each in `volumes` only. Outside `resources` and both bicep modules: identical. Neither publish started a container. |
| 2. Image data directories | **PASS** | `PGDATA` = `/var/lib/postgresql/data`; `$HOME` = `/var/lib/rabbitmq`. The tags are the ones `AppHost.cs:88-89` and `:126` pin. |
| 3. Data survives recreation | **PASS** | Postgres: the row written in `25f919644a21` is read back in `449cb63c17ce`, and the log says *"Skipping initialization"*. RabbitMQ: restart, present; recreate without `--hostname`, absent; recreate with a fixed `--hostname`, present. |
| 4. Tests (Release) | **PASS** | `Total tests: 16`, `Passed: 16`: 5 composition lanes and 11 persistence facts. |
| 5. Latency | **N/A** | Not on the SLO path. |

All times are UTC, 2026-12-17. No password or secret is reproduced here: the throwaway containers used a throwaway password, and the
manifest holds only `{…Password.value}` placeholders. The machine was heavily loaded throughout (load average 36 to 75).

**§IV: N/A, not on the SLO path.** The change is confined to the publish-mode composition of `postgres` and `rabbitmq`. No run-mode
resource changes, and nothing on the event-to-overlay path is touched.

---

## Code

- **Branch**: `fix/3328-publish-composition` at `e13e2f33`, worktree `.claude/worktrees/3328`, clean tree.
- **Develop**: `origin/develop` at `67cba55e`, which is the branch's merge-base. It ran in a throwaway detached worktree,
  `.claude/worktrees/3328-dev`, removed afterwards.
- **Toolchain**: SDK `10.0.405` (`~/.dotnet`), Aspire AppHost `13.6.5+b33d222049f1ecc3bc7257ec07b622fe550b2580`, Docker `29.5.2`.

## Step 1: the emitted manifest (PASS)

### How

On each side, from its own worktree:

```sh
export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet
dotnet run --project src/AppHost -- --operation publish --publisher manifest --output-path <scratch>/<side>/manifest.json
jq -S .resources develop/manifest.json > develop/resources.json
jq -S .resources branch/manifest.json  > branch/resources.json
sed 's#/worktrees/3328-dev/#/worktrees/3328/#g' develop/resources.json > develop/resources.normalised.json
diff -u develop/resources.normalised.json branch/resources.json
```

| Side | Window | Exit | Last line (excerpt) |
|---|---|---|---|
| branch | 14:51:07Z-14:51:23Z (15.8 s) | 0 | `Published manifest to: …/v527/branch/manifest.json` |
| develop | 14:51:35Z-14:52:03Z (27.4 s) | 0 | `Published manifest to: …/v527/develop/manifest.json` |

### Why the diff is normalised

The raw diff has 182 lines. Every hunk but the two volume hunks is a relative `path`, `source`, `context` or `dockerfile` value, and
each such value embeds the name of the checkout it was published from: `3328-dev` on develop, `3328` on the branch. The two sides
had to run from different worktrees, so this is the run setup, not the change. One `sed` on that one path segment removes all of
those hunks and nothing else. The raw diff is kept in full below, so the normalisation can be checked.

### The diff (verbatim, normalised)

```diff
--- develop/resources.normalised.json	2026-12-17 15:53:51
+++ branch/resources.json	2026-12-17 15:53:30
@@ -756,7 +756,14 @@
       "POSTGRES_USER": "{PostgresUser.value}"
     },
     "image": "docker.io/timescale/timescaledb:2.27.1-pg17",
-    "type": "container.v0"
+    "type": "container.v0",
+    "volumes": [
+      {
+        "name": "smartsentineleye.apphost-76733e3715-postgres-data",
+        "readOnly": false,
+        "target": "/var/lib/postgresql/data"
+      }
+    ]
   },
   "rabbitmq": {
     "bindings": {
@@ -779,7 +786,14 @@
       "RABBITMQ_DEFAULT_USER": "guest"
     },
     "image": "docker.io/library/rabbitmq:4-management-alpine",
-    "type": "container.v0"
+    "type": "container.v0",
+    "volumes": [
+      {
+        "name": "smartsentineleye.apphost-76733e3715-rabbitmq-data",
+        "readOnly": false,
+        "target": "/var/lib/rabbitmq"
+      }
+    ]
   },
   "storage": {
     "path": "storage.module.bicep",
```

The `-"type": "container.v0"` / `+"type": "container.v0",` pair is the JSON comma before the new key, not a change of `type`.

### Key-level checks (verbatim)

```text
=== differing resources after normalisation:
["postgres","rabbitmq"]
{"resource":"postgres","changedKeys":["volumes"]}
{"resource":"rabbitmq","changedKeys":["volumes"]}
=== outside resources:
identical
=== bicep:
bicep identical
```

- **No resource was added or removed.** Both key-set differences are `[]`.
- **Develop has no `volumes` on any resource.** The branch has them on `postgres` and `rabbitmq` only, one each.
- **No `RABBITMQ_NODENAME`.** On both sides the rabbitmq `env` keys are `["RABBITMQ_DEFAULT_PASS","RABBITMQ_DEFAULT_USER"]`. Publish
  pins no node name, as the spike found (see step 3).
- **The volume name** is Aspire's default, `smartsentineleye.apphost-76733e3715-{postgres,rabbitmq}-data`. That is the same hash the
  spike recorded. FR-006 holds: the change names no volume.

### Publish mode started no container

- **Branch window**: `docker events --since 14:51:07Z --until 14:51:23Z --filter type=container --filter type=volume` returned **0
  events**.
- **Develop window**: the same query returned **57 events**, and **none were caused by this publish**. Seven containers were created
  at 14:51:36Z-14:51:53Z: `postgres-jyeqmtjs`, `rabbitmq-swmaqbrf`, `storage-jautsyzt`, `fixture-video-emqjyraj`, `keycloak-anvpvkkf`,
  `mediamtx-myxgfefk` and a `tunnel-proxy-…`. Every one carries
  `com.microsoft.developer.usvc-dev.creatorProcessId=68187`. That PID is a DCP (`…/aspire.hosting.orchestration.osx-arm64/13.6.5/tools/dcp
  run-controllers`, started 14:51:34Z). Its children were `dotnet run --project …/worktrees/3314/src/…` processes, and the bind mounts
  point at `…/worktrees/3314/src/AppHost/Resources/…`. Beside it ran a run-mode AppHost from that worktree:
  `…/worktrees/3314/src/AppHost/bin/Debug/net10.0/SmartSentinelEye.AppHost PersistentStack=false ScenarioSimulator=false`.
  **This was another lane's stack (#3314), whose DCP started 1 s before this publish began.** No container on the machine mounted a `3328` or
  `3328-dev` path (count `0`). It was left untouched, and it had shut down by the cleanup at 15:02:30Z.

### The raw diff (verbatim except for one substitution)

The one substitution: each value's shared prefix, `../../../../../../../../Users/<user>/RiderProjects/smart-sentinel-eye/.claude/`,
is shown as `…/`. Everything else is byte-for-byte.

<details><summary>182 lines</summary>

```diff
--- develop/resources.json	2026-12-17 15:53:30
+++ branch/resources.json	2026-12-17 15:53:30
@@ -182,7 +182,7 @@
       "services__system-variables__http__0": "{system-variables.bindings.http.url}",
       "services__system-variables__https__0": "{system-variables.bindings.https.url}"
     },
-    "path": "…/worktrees/3328-dev/src/ApiGateway/SmartSentinelEye.ApiGateway.csproj",
+    "path": "…/worktrees/3328/src/ApiGateway/SmartSentinelEye.ApiGateway.csproj",
     "type": "project.v0"
   },
   "audit-db": {
@@ -233,7 +233,7 @@
       "services__identity__https__0": "{identity.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/AuditObservability/Api/SmartSentinelEye.AuditObservability.Api.csproj",
+    "path": "…/worktrees/3328/src/AuditObservability/Api/SmartSentinelEye.AuditObservability.Api.csproj",
     "type": "project.v0"
   },
   "automation": {
@@ -277,7 +277,7 @@
       "services__identity__https__0": "{identity.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/Automation/Api/SmartSentinelEye.Automation.Api.csproj",
+    "path": "…/worktrees/3328/src/Automation/Api/SmartSentinelEye.Automation.Api.csproj",
     "type": "project.v0"
   },
   "automation-db": {
@@ -329,7 +329,7 @@
       "services__identity__https__0": "{identity.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/CameraCatalog/Api/SmartSentinelEye.CameraCatalog.Api.csproj",
+    "path": "…/worktrees/3328/src/CameraCatalog/Api/SmartSentinelEye.CameraCatalog.Api.csproj",
     "type": "project.v0"
   },
   "camera-catalog-db": {
@@ -381,7 +381,7 @@
       "services__keycloak__http__0": "{keycloak.bindings.http.url}",
       "services__mosquitto__mqtt__0": "{mosquitto.bindings.mqtt.url}"
     },
-    "path": "…/worktrees/3328-dev/src/EventIngestion/Api/SmartSentinelEye.EventIngestion.Api.csproj",
+    "path": "…/worktrees/3328/src/EventIngestion/Api/SmartSentinelEye.EventIngestion.Api.csproj",
     "type": "project.v0"
   },
   "event-ingestion-db": {
@@ -428,7 +428,7 @@
       "services__event-ingestion__https__0": "{event-ingestion.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/Identity/Api/SmartSentinelEye.Identity.Api.csproj",
+    "path": "…/worktrees/3328/src/Identity/Api/SmartSentinelEye.Identity.Api.csproj",
     "type": "project.v0"
   },
   "identity-db": {
@@ -443,7 +443,7 @@
     "bindMounts": [
       {
         "readOnly": true,
-        "source": "…/worktrees/3328-dev/src/AppHost/Realms",
+        "source": "…/worktrees/3328/src/AppHost/Realms",
         "target": "/opt/keycloak/data/import"
       }
     ],
@@ -515,7 +515,7 @@
       "services__identity__https__0": "{identity.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/LayoutComposition/Api/SmartSentinelEye.LayoutComposition.Api.csproj",
+    "path": "…/worktrees/3328/src/LayoutComposition/Api/SmartSentinelEye.LayoutComposition.Api.csproj",
     "type": "project.v0"
   },
   "layout-composition-db": {
@@ -526,7 +526,7 @@
     "bindMounts": [
       {
         "readOnly": false,
-        "source": "…/worktrees/3328-dev/src/AppHost/Resources/mediamtx.yml",
+        "source": "…/worktrees/3328/src/AppHost/Resources/mediamtx.yml",
         "target": "/mediamtx.yml"
       }
     ],
@@ -649,24 +649,24 @@
       "SYSTEM_VARIABLES_DB_USERNAME": "{PostgresUser.value}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/MigrationRunner/SmartSentinelEye.MigrationRunner.csproj",
+    "path": "…/worktrees/3328/src/MigrationRunner/SmartSentinelEye.MigrationRunner.csproj",
     "type": "project.v0"
   },
   "mosquitto": {
     "bindMounts": [
       {
         "readOnly": false,
-        "source": "…/worktrees/3328-dev/src/AppHost/mosquitto/mosquitto.conf",
+        "source": "…/worktrees/3328/src/AppHost/mosquitto/mosquitto.conf",
         "target": "/mosquitto/config/mosquitto.conf"
       },
       {
         "readOnly": false,
-        "source": "…/worktrees/3328-dev/src/AppHost/mosquitto/passwords.txt",
+        "source": "…/worktrees/3328/src/AppHost/mosquitto/passwords.txt",
         "target": "/mosquitto/config/passwords.txt"
       },
       {
         "readOnly": false,
-        "source": "…/worktrees/3328-dev/src/AppHost/mosquitto/acl.txt",
+        "source": "…/worktrees/3328/src/AppHost/mosquitto/acl.txt",
         "target": "/mosquitto/config/acl.txt"
       }
     ],
@@ -679,8 +679,8 @@
       }
     },
     "build": {
-      "context": "…/worktrees/3328-dev/src/AppHost/mosquitto",
-      "dockerfile": "…/worktrees/3328-dev/src/AppHost/mosquitto/Dockerfile"
+      "context": "…/worktrees/3328/src/AppHost/mosquitto",
+      "dockerfile": "…/worktrees/3328/src/AppHost/mosquitto/Dockerfile"
     },
     "env": {
       "SSE_JWT_JWKS_URI": "{keycloak.bindings.http.url}/realms/smart-sentinel-eye/protocol/openid-connect/certs"
@@ -728,7 +728,7 @@
       "services__identity__https__0": "{identity.bindings.https.url}",
       "services__keycloak__http__0": "{keycloak.bindings.http.url}"
     },
-    "path": "…/worktrees/3328-dev/src/OverlayDesigner/Api/SmartSentinelEye.OverlayDesigner.Api.csproj",
+    "path": "…/worktrees/3328/src/OverlayDesigner/Api/SmartSentinelEye.OverlayDesigner.Api.csproj",
     "type": "project.v0"
   },
   "overlay-designer-db": {
@@ -756,7 +756,14 @@
       "POSTGRES_USER": "{PostgresUser.value}"
     },
     "image": "docker.io/timescale/timescaledb:2.27.1-pg17",
-    "type": "container.v0"
+    "type": "container.v0",
+    "volumes": [
+      {
+        "name": "smartsentineleye.apphost-76733e3715-postgres-data",
+        "readOnly": false,
+        "target": "/var/lib/postgresql/data"
+      }
+    ]
   },
   "rabbitmq": {
     "bindings": {
@@ -779,7 +786,14 @@
       "RABBITMQ_DEFAULT_USER": "guest"
     },
     "image": "docker.io/library/rabbitmq:4-management-alpine",
-    "type": "container.v0"
+    "type": "container.v0",
+    "volumes": [
+      {
+        "name": "smartsentineleye.apphost-76733e3715-rabbitmq-data",
+        "readOnly": false,
+        "target": "/var/lib/rabbitmq"
+      }
+    ]
   },
   "storage": {
     "path": "storage.module.bicep",
@@ -840,7 +854,7 @@
       "services__mediamtx__api__0": "{mediamtx.bindings.api.url}",
       "services__mediamtx__whep__0": "{mediamtx.bindings.whep.url}"
     },
-    "path": "…/worktrees/3328-dev/src/StreamDistribution/Api/SmartSentinelEye.StreamDistribution.Api.csproj",
+    "path": "…/worktrees/3328/src/StreamDistribution/Api/SmartSentinelEye.StreamDistribution.Api.csproj",
     "type": "project.v0"
   },
   "stream-distribution-db": {
@@ -893,7 +907,7 @@
       "services__overlay-designer__http__0": "{overlay-designer.bindings.http.url}",
       "services__overlay-designer__https__0": "{overlay-designer.bindings.https.url}"
     },
-    "path": "…/worktrees/3328-dev/src/SystemVariables/Api/SmartSentinelEye.SystemVariables.Api.csproj",
+    "path": "…/worktrees/3328/src/SystemVariables/Api/SmartSentinelEye.SystemVariables.Api.csproj",
     "type": "project.v0"
   },
   "system-variables-db": {
```

</details>

## Step 2: the targets are where the pinned images keep their data (PASS)

The tags match the pins today: `AppHost.cs:88-89` (`timescale/timescaledb`, `2.27.1-pg17`) and `:126` (`4-management-alpine`). The
manifest's `image` values are the same: `docker.io/timescale/timescaledb:2.27.1-pg17` and `docker.io/library/rabbitmq:4-management-alpine`.

```text
$ docker run --rm --name v527-pgdata --entrypoint printenv timescale/timescaledb:2.27.1-pg17 PGDATA
/var/lib/postgresql/data
exit=0
$ docker run --rm --name v527-rmqhome --entrypoint sh rabbitmq:4-management-alpine -c 'echo $HOME'
/var/lib/rabbitmq
exit=0
$ docker image inspect (repo digests)
[timescale/timescaledb:2.27.1-pg17] [timescale/timescaledb@sha256:6e4b469dee0395a8a6d8c818384b0226a749997a29a312f314413f98e4161f82] created=2026-05-19T11:27:36.264264393Z
[rabbitmq:4-management-alpine] [rabbitmq@sha256:e9c134e8b52728c318298028ece105cee663df795de370155869843fcdd04a1a] created=2026-12-09T21:49:33.59205113Z
$ docker image inspect (declared volumes)
[timescale/timescaledb:2.27.1-pg17] Volumes={"/var/lib/postgresql/data":{}}
[rabbitmq:4-management-alpine] Volumes={"/var/lib/rabbitmq":{}}
```

The RabbitMQ `4-management-alpine` tag currently resolves to **RabbitMQ 4.4.1** (`RABBITMQ_VERSION`), built 2026-12-09.

## Step 3: the declared volume keeps the data (PASS)

All containers and volumes were named `v527-*`. None published a host port, and every command addressed a container or volume by its
exact name.

### Postgres (PASS)

Excerpt. The lines shown are verbatim; the `psql` command lines and the readiness-wait lines are omitted, and the password is
elided.

```text
## run 1 14:54:07Z
$ docker run -d --name v527-pg -e POSTGRES_PASSWORD=… -v v527-pg:/var/lib/postgresql/data timescale/timescaledb:2.27.1-pg17
25f919644a21d5099d7ab7e30d8df23730ec6aa9dfb7faddfe4dae3b868dd585
CREATE TABLE
INSERT 0 1
 id |            note             |            read_at
----+-----------------------------+-------------------------------
  1 | written before docker rm -f | 2026-12-17 14:54:09.752573+00
(1 row)
{"Type":"volume","Name":"v527-pg","Destination":"/var/lib/postgresql/data"}
## docker rm -f 14:54:09Z
$ docker rm -f v527-pg
v527-pg
## run 2, same volume 14:54:10Z
$ docker run -d --name v527-pg -e POSTGRES_PASSWORD=… -v v527-pg:/var/lib/postgresql/data timescale/timescaledb:2.27.1-pg17
449cb63c17ce49df42c416847289d1307cbe2f6230965f80f035095a48841ad9
PostgreSQL Database directory appears to contain a database; Skipping initialization
2026-12-17 14:54:10.444 UTC [1] LOG:  database system is ready to accept connections
 id |            note             |            read_at
----+-----------------------------+-------------------------------
  1 | written before docker rm -f | 2026-12-17 14:54:12.513812+00
(1 row)
```

`psql` connected over `-h 127.0.0.1`. The entrypoint's first-boot server listens on the Unix socket only, so the row was written to
the final server, not to the init-time one.

### RabbitMQ (PASS; attempt 2)

Each `docker exec` ran as `-u rabbitmq`. The wait was on the server's own *"Server startup complete"* log line (see *Deviations* for
why). The queue was a durable classic queue, `v527-q`, and the message was published with `delivery_mode: 2`. Excerpt. The lines
shown are verbatim, with some lines omitted. Every `list_queues` printed the `Timeout: 60.0 seconds ...` / `Listing queues for vhost /
...` preamble; it is kept only in A1, and in A3, where nothing follows it.

```text
## A1. run without --hostname, volume v527-rmq (15:00:48Z)
container id: 33100f4f13d2
$ docker exec -u rabbitmq v527-rmq hostname
33100f4f13d2
$ docker exec -u rabbitmq v527-rmq rabbitmqctl eval 'node().'
rabbit@33100f4f13d2
$ docker exec -u rabbitmq v527-rmq ls -1 /var/lib/rabbitmq/mnesia
rabbit@33100f4f13d2
rabbit@33100f4f13d2-feature_flags
rabbit@33100f4f13d2-plugins-expand
rabbit@33100f4f13d2.pid
$ docker exec -u rabbitmq v527-rmq rabbitmqadmin --non-interactive queues declare --name v527-q --type classic --durable true
$ docker exec -u rabbitmq v527-rmq rabbitmqadmin --non-interactive publish message --routing-key v527-q --payload 'persistent, published before restart' --properties '{"delivery_mode":2}'
Message published and routed successfully
$ docker exec -u rabbitmq v527-rmq rabbitmqctl list_queues name durable messages messages_persistent
Timeout: 60.0 seconds ...
Listing queues for vhost / ...
name	durable	messages	messages_persistent
v527-q	true	1	1

## A2. docker restart (15:00:54Z)
container id: 33100f4f13d2
rabbit@33100f4f13d2
name	durable	messages	messages_persistent
v527-q	true	1	1

## A3. docker rm -f, re-run on the same volume WITHOUT --hostname (15:01:00Z)
container id: 6ea74455c810
$ docker exec -u rabbitmq v527-rmq hostname
6ea74455c810
rabbit@6ea74455c810
$ docker exec -u rabbitmq v527-rmq ls -1 /var/lib/rabbitmq/mnesia
rabbit@33100f4f13d2
rabbit@33100f4f13d2-feature_flags
rabbit@33100f4f13d2-plugins-expand
rabbit@33100f4f13d2.pid
rabbit@6ea74455c810
rabbit@6ea74455c810-feature_flags
rabbit@6ea74455c810-plugins-expand
rabbit@6ea74455c810.pid
$ docker exec -u rabbitmq v527-rmq rabbitmqctl list_queues name durable messages messages_persistent
Timeout: 60.0 seconds ...
Listing queues for vhost / ...

## A4 (beyond the plan). docker rm -f, re-run on the same volume with --hostname 33100f4f13d2, the FIRST container's hostname (15:01:05Z)
container id: 365e613097fa
rabbit@33100f4f13d2
name	durable	messages	messages_persistent
v527-q	true	1	1

## B1. fixed --hostname v527-rmq-node, fresh volume v527-rmq-fixed (15:01:11Z)
container id: 75a46395257f
'rabbit@v527-rmq-node'
Message published and routed successfully
name	durable	messages	messages_persistent
v527-q	true	1	1

## B2. docker rm -f, re-run on the same volume with the same --hostname (15:01:17Z)
container id: 7df6a7db4fef
$ docker exec -u rabbitmq v527-rmq-fixed hostname
v527-rmq-node
'rabbit@v527-rmq-node'
$ docker exec -u rabbitmq v527-rmq-fixed ls -1 /var/lib/rabbitmq/mnesia
rabbit@v527-rmq-node
rabbit@v527-rmq-node-feature_flags
rabbit@v527-rmq-node-plugins-expand
rabbit@v527-rmq-node.pid
name	durable	messages	messages_persistent
v527-q	true	1	1
```

| Case | Plan expects | Observed |
|---|---|---|
| A2 `docker restart` | present | **present**: same container id, same node, `v527-q  true  1  1` |
| A3 `rm -f`, re-run without `--hostname` | absent | **absent**: the new node is `rabbit@6ea74455c810`, and `list_queues` prints no row |
| B2 `rm -f`, re-run with the same fixed `--hostname` | present | **present**: `rabbit@v527-rmq-node`, `v527-q  true  1  1` |
| A4 (beyond the plan) `rm -f`, re-run with the **first** container's hostname | not in the plan | **present**: `rabbit@33100f4f13d2`, `v527-q  true  1  1` |

### RabbitMQ: against the Edge Case

**It does not differ.** The spec says RabbitMQ keeps its data under `rabbit@<hostname>`, and that in the pinned image the hostname is
the container id. A1 shows the hostname is the container id's first 12 hex digits. The spec also says the volume keeps the broker
across a restart (A2), but across a recreation only if the hostname is stable (A3 against B2). All three hold on RabbitMQ 4.4.1.

Two refinements, offered to the orchestrator for the spec and for the #1015 comment. **Neither is a contradiction**:

1. **"Absent" after recreation means orphaned, not deleted.** A3's listing shows the first node's directory is still in the volume,
   beside the new node's. A4 brings the queue and its persistent message back by giving a new container the old hostname. A recreated
   broker in a deployment without a stable hostname therefore starts empty while the old data stays on the claim, unreferenced. Every
   recreation adds one more node directory.
2. **A root-run Erlang CLI can stop the broker's first boot on an empty volume** (*Deviations*, attempt 1). The image sets
   `HOME=/var/lib/rabbitmq` for root too: step 2 printed it as uid 0. The entrypoint drops to `su-exec rabbitmq` after it chowns
   `/var/lib/rabbitmq`. A `rabbitmq-diagnostics` run as root inside the container before the server writes its cookie therefore leaves
   `.erlang.cookie` as uid 0, mode `0400`, **on the volume**. The server (uid 100) then fails with `eacces`, and the next start heals it:
   the entrypoint chowns again. Observed with `docker exec`. That an orchestrator's exec probes would do the same is **[ASSUMPTION],
   not observed**, and is #1015's to judge if it chooses exec probes.

## Step 4: tests (PASS)

```sh
dotnet test tests/Integration.Tests -c Release --blame-hang-dump-type none \
  --filter "FullyQualifiedName~AppHostCompositionCharacterisationTests|FullyQualifiedName~AppHostStackPersistenceTests" \
  --logger "console;verbosity=normal"
```

Run at 14:51:56Z-14:52:53Z on `e13e2f33`. The build reported 0 errors and 70 advisory warnings (S104 ×2, S107 ×35, S138 ×33), the
figure T005-T008 recorded. Excerpt:

```text
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_integration_fixture_composes_no_persistent_container_and_no_volume [286 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.A_published_store_mounts_a_data_volume_at_its_data_directory(resource: "rabbitmq", target: "/var/lib/rabbitmq") [16 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.A_published_store_mounts_a_data_volume_at_its_data_directory(resource: "postgres", target: "/var/lib/postgresql/data") [12 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_e2e_boot_line_disables_persistence [9 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostCompositionCharacterisationTests.The_composed_model_matches_the_committed_snapshot_of_the_lane(lane: "EndToEndJob") [340 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_e2e_lane_composes_no_persistent_container [13 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_developer_lane_keeps_its_persistent_containers_volumes_and_pgadmin [30 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostCompositionCharacterisationTests.The_composed_model_matches_the_committed_snapshot_of_the_lane(lane: "Developer") [44 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_e2e_lane_mounts_no_data_volume [20 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostCompositionCharacterisationTests.The_composed_model_matches_the_committed_snapshot_of_the_lane(lane: "Unparseable") [36 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_e2e_lane_keeps_the_web_apps_the_gateway_budget_and_the_ice_port_map [22 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostCompositionCharacterisationTests.The_composed_model_matches_the_committed_snapshot_of_the_lane(lane: "Publish") [24 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_e2e_lane_composes_no_pgadmin [16 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.An_unparseable_switch_keeps_the_stack_persistent [18 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostStackPersistenceTests.The_publish_lane_pins_no_container_lifetime_and_composes_no_pgadmin [15 ms]
  Passed SmartSentinelEye.Integration.Tests.AppHostCompositionCharacterisationTests.The_composed_model_matches_the_committed_snapshot_of_the_lane(lane: "IntegrationFixture") [42 ms]

Test Run Successful.
Total tests: 16
     Passed: 16
```

That is all five composition lanes, the eight existing persistence facts, R1 (both cases) and R2.

## Step 5: latency (N/A)

**N/A: not on the SLO path.** No leg of the §IV table is touched. The change adds a data volume to two containers in publish mode only;
no run-mode resource and nothing between event arrival and overlay render changes.

## Cleanup

```text
## before cleanup (15:02:30Z)
$ docker ps -a --filter name=v527
v527-rmq-fixed	Up About a minute
v527-rmq	Up About a minute
v527-pg	Up 8 minutes
$ docker volume ls --filter name=v527
v527-pg
v527-rmq
v527-rmq-fixed
## cleanup
$ docker rm -f v527-pg v527-rmq v527-rmq-fixed
v527-pg
v527-rmq
v527-rmq-fixed
$ docker volume rm v527-pg v527-rmq v527-rmq-fixed
v527-pg
v527-rmq
v527-rmq-fixed
## after cleanup (15:02:30Z)
$ docker ps -a --filter name=v527 --format '{{.Names}}'
(no output)
$ docker volume ls --filter name=v527 --format '{{.Name}}'
(no output)
$ docker ps -a --format '{{.Names}}' | grep -c v527
0
$ docker volume ls --format '{{.Name}}' | grep -c v527
0
```

- **No anonymous volume was left behind.** The probes in steps 2 and 3 ran with `--rm`, and no volume on the machine has a `CreatedAt`
  at or after 14:51:00Z (count `0`).
- **No other container or volume was touched**: no `smartsentineleye.apphost-*` volume, nothing from the #3314 stack, and neither of
  the two exited `tunnel-proxy-*` containers from 2026-12-14 and 2026-12-15.
- **The `3328-dev` worktree was removed** with `git worktree remove`.

## Deviations

- **RabbitMQ attempt 1 failed to boot, and the verification method caused it.** The first script waited for readiness with
  `docker exec v527-rmq rabbitmq-diagnostics -q check_running`, which runs as root. The server was slow to start under load, and the
  log shows:

  ```text
  2026-12-17 14:55:13.259216+00:00 [error] <0.153.0> Error when reading /var/lib/rabbitmq/.erlang.cookie: eacces
  …
  2026-12-17 14:55:13.346243+00:00 [error] <0.144.0> BOOT FAILED
  ```

  Excerpt of the volume, read with a `--rm` probe container:

  ```text
  -r--------    1 0        0               20 Dec 17 00:00 .erlang.cookie
  drwxrwxrwt    2 100      101           4096 Dec 17 14:55 /var/lib/rabbitmq
  ```

  - **The entrypoint rules out every other writer.** Its first lines are `find /var/lib/rabbitmq \! -user rabbitmq -exec chown rabbitmq
    '{}' +` followed by `exec su-exec rabbitmq …`. The only root process left after that point was the verifier's `docker exec`.
  - **Confirmed by restarting the failed container** (`docker start v527-rmq`, 15:00:21Z): `Server startup complete; 4 plugins started.`
    after about 6 s, with the cookie now `-r-------- 1 100 0`.
  - **The attempt was discarded.** Its container and volume were removed before attempt 2 began at 15:00:48Z. Attempt 2 waited on the log line and ran every
    exec as `-u rabbitmq`. Attempt 1's queue was never declared, so no observation in step 3 comes from it.
- **Step 3 A4 is beyond the plan.** It was added to tell whether A3's absence is a deletion or an orphaning.
- **Step 4 overlapped the develop publish** (14:51:56Z against 14:51:35Z-14:52:03Z). They ran in different worktrees and
  configurations (Release in `3328`, Debug in `3328-dev`), and neither touches Docker.
- **The raw manifest diff is normalised** for the checkout directory name (step 1, *Why the diff is normalised*). The raw diff is
  given in full.

## Not covered

- **No publisher consumed the manifest.** Nothing turns `volumes` into a claim, size or storage class. That is #1015's, and FR-006 keeps
  this change out of it.
- **Whether the volume name's hash depends on the checkout location** (spec Edge Cases, [ASSUMPTION]) was **not observed**. Only the
  branch side emits a volume, so there is no second name to compare. The hash equals the spike's, but this note cannot say which
  checkout the spike ran in.
- **The Aspire-published containers themselves were not run.** Step 3 used the pinned images with `docker run` and the manifest's
  volume targets, not the manifest's full env or args (for example postgres' `max_connections=500` and the SCRAM settings). The claim
  verified is "a volume at this target keeps this image's data", not "this manifest deploys".
- **RabbitMQ recreation was observed with classic queues only.** Quorum queues and streams, which Wolverine does not declare here, were
  not tried.
- **`aspire publish` was not run.** Only the manifest route was, as plan §Phase 5 specifies.
- **Keycloak (US2)** is a comment-only change, covered by the characterisation lanes in step 4. Its publish-mode refusals are the spec's
  claim 4 evidence and were not re-observed here.
