namespace SmartSentinelEye.AppHost;

// #2254 / spec 188: `builder.AddParameter(name, literal, secret)` — the
// overload every call site in AppHost.cs used — never reads
// `builder.Configuration`, so a `Parameters:<name>=<value>` command-line
// argument was silently inert. This wraps the same overload so the
// configuration key Aspire's own configuration-backed overloads would read
// takes precedence over the literal, without setting `ParameterResource.Default`
// (which would leak secret defaults into `aspire publish` manifests).
//
// `Parameters:<name>` is read from `builder.Configuration`, so anything that
// provider chain feeds it works: a `Parameters__<name>` environment variable
// or a user-secrets entry resolve to the same key, not just a literal
// `Parameters:<name>=...` command-line argument — and for a real secret,
// prefer one of those two, since a command-line argument sits in process
// listings and shell history on a shared machine.
//
// Trap for `PostgresPassword`, `KeycloakPassword` and `RabbitMqPassword`
// specifically: in run mode (`isRunMode && !isE2ETests` in AppHost.cs),
// postgres, keycloak and rabbitmq run with `ContainerLifetime.Persistent` +
// `WithDataVolume()`, and all three only apply a credential at
// container-initialization time (Postgres's `POSTGRES_PASSWORD` at initdb,
// Keycloak's admin bootstrap on an empty DB, RabbitMQ's `default_pass` on a
// fresh Mnesia directory). Overriding one of these three via `Parameters:`
// changes what the *service* expects but not what the *already-initialized
// persistent container* holds, so every consumer is handed a new credential
// against a server still running the old one — surfacing as stack-wide auth
// failures under a `FailedToStart` with no useful log. Fix: `docker rm` the
// affected container **and its data volume**, not just the container (see
// this repo's own recorded traps: a reused `keycloak-data` volume keeps a
// stale realm, and a persistent container keeps its old args).
//
// `MigrationRunnerClientPrivateKey` has the same trap through the realm instead
// of a container: the matching public key is registered on the migration-runner
// client by Realms/smart-sentinel-eye-realm.json, which is imported only into
// an empty Keycloak. Overriding the private key against a reused `keycloak-data`
// volume hands the job a key the stale realm does not verify, so the mint is
// refused; drop the `keycloak-data` volume together with the key it was
// imported with.
//
// The other eight parameters (`PostgresUser`, `AuditUrlRedactionApply`, `MediaMtxApiSecret` and the five
// `*ClientSecret` values — written as a sum because this count
// already drifted silently once) are injected into services only and have no
// such trap. `ObjectStoreSecretKey` reaches a container, but the store keeps no
// copy of it: a recreated container takes the new value with its old volume.
internal static class OverridableParameters
{
    internal static IResourceBuilder<ParameterResource> AddOverridableParameter(
        this IDistributedApplicationBuilder builder,
        string name,
        string fallback,
        bool secret = false)
    {
        var configured = builder.Configuration["Parameters:" + name];

        return builder.AddParameter(
            name,
            string.IsNullOrEmpty(configured) ? fallback : configured,
            secret: secret);
    }
}
