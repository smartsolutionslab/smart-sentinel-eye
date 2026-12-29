# Mosquitto chart: the MQTT broker in production

One broker per deployment (ADR-0095). It has never been installed on a cluster: there is no production deployment yet
(issue #1015).

## What it sets up

- a single-replica StatefulSet with a volume for `/mosquitto/data`
- TLS on 8883 and no plaintext port; the probes use 8883 too
- Keycloak tokens as the only credential (ADR-0100); there is no password file
- an access list from `values.yaml`: each device publishes on its own topics, event-ingestion reads
- a cert-manager `Certificate`. The broker reloads a renewed certificate within about two minutes and keeps
  the open connections.

`files/mosquitto.conf` is the broker's configuration. `MosquittoProductionConfigTests` holds its queue, memory and
save settings to the values of the dev configuration, which explains them.

## Before installing

1. **The image.** Build it from `src/AppHost/mosquitto/Dockerfile` and push it to your registry. No workflow does this
   yet. The stock `eclipse-mosquitto` image lacks the auth plugin and does not start with this configuration.
2. **cert-manager**, with an issuer the devices trust.
3. **The required values**: `image.repository`, `image.tag`, `keycloak.jwksUri`, `tls.dnsNames`, `tls.issuer.name`.
   The chart does not render without them.
4. **event-ingestion**: `Mosquitto__UseTls=true` and the endpoint `<host>:8883`. The host must be one of
   `tls.dnsNames`, and the service must trust the issuer.

```sh
helm template broker deploy/helm/mosquitto -f my-values.yaml
```
