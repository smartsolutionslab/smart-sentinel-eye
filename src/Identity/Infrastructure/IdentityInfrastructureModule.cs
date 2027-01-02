using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Application.Queries;
using SmartSentinelEye.Identity.Application.Queries.Handlers;
using SmartSentinelEye.Identity.Application.WebhookIntegrations;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Domain.RegisteredClient.Events;
using SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;
using SmartSentinelEye.Identity.Infrastructure.Persistence;
using SmartSentinelEye.Identity.Infrastructure.Revocation;
using SmartSentinelEye.Identity.Infrastructure.WebhookIntegrations;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.ServiceDefaults.Persistence;
using SmartSentinelEye.ServiceDefaults.Resilience;
using SmartSentinelEye.ServiceDefaults.Revocation;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Contracts.Identity;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using Wolverine;

namespace SmartSentinelEye.Identity.Infrastructure;

/// <summary>
/// Composition root for the Identity Infrastructure layer
/// (ADR-0051). Wires persistence, Keycloak admin REST client,
/// command handlers, and the Wolverine outbox.
/// </summary>
public static class IdentityInfrastructureModule
{
    public const string ContextName = "identity";
    public const string OutboxSchema = "wolverine_identity";
    public const string KeycloakResourceName = "keycloak";

    public static IHostApplicationBuilder AddIdentityInfrastructure(this IHostApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        AddPersistenceAndClock(builder);

        builder.AddKeycloakAdminClient();

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics.AddMeter(WebhookClientDisableDeadLetters.MeterName));

        AddWebhookIntegrationStatusLookup(builder.Services);
        AddStartupSweeps(builder.Services);
        AddCommandAndDomainEventHandlers(builder.Services);
        AddQueryHandlersAndIdempotency(builder.Services);
        AddRevocationSource(builder.Services);

        builder.AddWolverineForContext<IdentityDbContext>(
            moduleQueuePrefix: ContextName,
            outboxSchema: OutboxSchema,
            postgresConnectionName: IdentityPersistenceModule.DatabaseConnectionName,
            // Spec 328 (#2629): the revocation listener's failure policy reschedules
            // through ScheduleRetry rather than completing or dead-lettering outright
            // (WebhookIntegrationRevokedFailurePolicy), so its delivery needs to survive
            // the retry ladder somewhere durable. RabbitMQ listeners default to
            // Mode=Inline, which leaves the original delivery unacknowledged on the
            // channel for as long as a reschedule is pending; UseDurableInbox() moves it
            // into the Postgres inbox instead. Scoped to exactly these two message types
            // (the second retries a failed race-path disable) — every other Identity
            // listener keeps the Inline default.
            durableInboxMessageTypes: [typeof(WebhookIntegrationRevokedV1), typeof(WebhookClientRaceDisableFailed)],
            // ADR-0185: these four are published for audit-before-disclosure
            // or as an admin change, so their RabbitMQ send is written to the Postgres
            // outbox with the commit instead of being sent inline and lost with the broker.
            durableOutboxMessageTypes:
            [
                typeof(WebhookIntegrationRotatedV1),
                typeof(DeviceRegisteredV1),
                typeof(KioskEnrolledV1),
                typeof(WebhookClientRaceDisableFailed),
            ],
            configureMore: ConfigureMessageHandling);

        return builder;
    }

    private static void AddPersistenceAndClock(IHostApplicationBuilder builder)
    {
        builder.AddIdentityPersistence();
        builder.EnrichPostgresDbContext<IdentityDbContext>();

        builder.Services
            .AddScoped<IRegisteredClientRepository, RegisteredClientRepository>()
            .AddScoped<IRegisteredClientQuerySource, RegisteredClientQuerySource>()
            .AddScoped<IDomainEventDispatcher, DomainEventDispatcher>()
            .AddSingleton<IClock, SystemClock>()
            .AddSingleton(TimeProvider.System);
    }

    private static void AddWebhookIntegrationStatusLookup(IServiceCollection services)
    {
        // Spec 318 (#2628): rotating a webhook client asks EventIngestion
        // whether the integration is revoked, over its already-published HTTP
        // API — the first synchronous cross-context call this context makes
        // (plan.md §III bounded exception, spec 017's precedent). Write path
        // only, carrying the caller's own token (plan §3), so an
        // EventIngestion outage stops rotation and nothing else.
        //
        // Registered by resource name so Aspire service discovery rewrites
        // "http://event-ingestion" — scheme included — to whatever that
        // resource publishes, in dev and on k3s alike. S1075/S5332 flag the
        // literal; neither applies, because it is a logical name rather than
        // an address.
        services
            .AddHttpContextAccessor()
            .AddTransient<CallerTokenForwardingHandler>();
        services.AddHttpClient<IWebhookIntegrationStatusLookup, EventIngestionWebhookIntegrationStatusLookup>(client =>
        {
#pragma warning disable S1075, S5332
            client.BaseAddress = new Uri("http://event-ingestion");
#pragma warning restore S1075, S5332
        }).AddHttpMessageHandler<CallerTokenForwardingHandler>();
    }

    private static void AddStartupSweeps(IServiceCollection services)
    {
        // Spec 092 / ADR-0134 Decision 1, which names a startup sweep and had
        // nothing behind it. Scoped, because the pass takes the scoped
        // IKeycloakAdminClient; the startup service is a singleton and resolves
        // it through a scope rather than taking it.
        //
        // Here and deliberately not in AddKeycloakAdminClient, which
        // MigrationRunner also calls: MigrationRunner runs to completion and
        // exits, and a sweep there would race the migration it exists to run.
        services
            .AddScoped<KioskPrivilegeSweep>()
            .AddHostedService<KioskPrivilegeSweepHostedService>();

        // Spec 320 (#2181): a cancellation between creating a device/kiosk
        // Keycloak client and saving its RegisteredClient row leaves the
        // client live with no row. Startup + hourly (plan §4.4), unlike the
        // kiosk sweep above: an orphan blocks an operator now, and a 24/7
        // Identity API may not restart for weeks.
        services
            .AddScoped<OrphanedClientSweep>()
            .AddHostedService<OrphanedClientSweepHostedService>();
    }

    private static void AddCommandAndDomainEventHandlers(IServiceCollection services)
    {
        // Domain event handler — fans out DeviceRegisteredV1 /
        // KioskEnrolledV1.
        services.AddScoped<
            IDomainEventHandler<ClientRegisteredDomainEvent>,
            ClientRegisteredDomainEventHandler>();

        // Hand-rolled command handler registrations.
        AddKioskCommandHandlers(services);
        AddDeviceCommandHandlers(services);
        AddWebhookCommandHandlers(services);
    }

    private static void AddKioskCommandHandlers(IServiceCollection services) =>
        services
            .AddScoped<EnrollKioskCommandHandler>()
            .AddScoped<
                ICommandHandler<EnrollKioskCommand, Result<KioskCredentialsDto, EnrollKioskError>>,
                EnrollKioskCommandHandler>()
            .AddScoped<DisableKioskCommandHandler>()
            .AddScoped<
                ICommandHandler<DisableKioskCommand, Result<RegisteredClientIdentifier, DisableKioskError>>,
                DisableKioskCommandHandler>();

    private static void AddDeviceCommandHandlers(IServiceCollection services) =>
        services
            .AddScoped<RegisterDeviceCommandHandler>()
            .AddScoped<
                ICommandHandler<RegisterDeviceCommand, Result<DeviceCredentialsDto, RegisterDeviceError>>,
                RegisterDeviceCommandHandler>()
            .AddScoped<DisableDeviceCommandHandler>()
            .AddScoped<
                ICommandHandler<DisableDeviceCommand, Result<RegisteredClientIdentifier, DisableDeviceError>>,
                DisableDeviceCommandHandler>();

    private static void AddWebhookCommandHandlers(IServiceCollection services) =>
        services
            .AddScoped<DisableWebhookClientCommandHandler>()
            .AddScoped<
                ICommandHandler<DisableWebhookClientCommand, Result<RegisteredClientIdentifier, DisableWebhookClientError>>,
                DisableWebhookClientCommandHandler>()
            .AddScoped<RotateWebhookClientCommandHandler>()
            .AddScoped<
                ICommandHandler<
                    RotateWebhookClientCommand,
                    Result<WebhookClientCredentialsDto, RotateWebhookClientError>>,
                RotateWebhookClientCommandHandler>();

    private static void AddQueryHandlersAndIdempotency(IServiceCollection services)
    {
        // Hand-rolled query handler registrations (read side; issues #826/#827).
        services.AddScoped<ListDevicesQueryHandler>();

        // ADR-0142. Scoped alongside the DbContext it writes through; the store is
        // per context because there is no shared database to hold one table in.
        services
            .AddScoped<IIdempotencyStore, IdempotencyStore<IdentityDbContext>>()
            .AddIdempotencyReservationSweep<IdentityDbContext>()
            .AddScoped<ReplayRegisteredClientQueryHandler>()
            .AddScoped<
                IQueryHandler<ListDevicesQuery, Result<IReadOnlyList<RegisteredClientSummaryDto>, ListClientsError>>,
                ListDevicesQueryHandler>()
            .AddScoped<ListKiosksQueryHandler>()
            .AddScoped<
                IQueryHandler<ListKiosksQuery, Result<IReadOnlyList<RegisteredClientSummaryDto>, ListClientsError>>,
                ListKiosksQueryHandler>()
            .AddScoped<ListWebhookClientsQueryHandler>()
            .AddScoped<
                IQueryHandler<ListWebhookClientsQuery, Result<IReadOnlyList<RegisteredClientSummaryDto>, ListClientsError>>,
                ListWebhookClientsQueryHandler>()
            .AddScoped<IUsernameLookup>(services => services.GetRequiredService<HttpKeycloakAdminClient>())
            .AddScoped<GetUsernamesQueryHandler>()
            .AddScoped<
                IQueryHandler<GetUsernamesQuery, Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>,
                GetUsernamesQueryHandler>()
            .AddScoped<FindUserQueryHandler>()
            .AddScoped<
                IQueryHandler<FindUserQuery, Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>,
                FindUserQueryHandler>();
    }

    private static void AddRevocationSource(IServiceCollection services)
    {
        // Spec 270 (ADR-0160 §3): Identity reads its own table for the
        // revocation snapshot rather than calling its own API. Replace, not
        // TryAdd — AddBearerAuthentication registers the default
        // HttpRevokedClientSource with TryAddSingleton, and this is the one
        // context that must not use it, regardless of registration order.
        services
            .AddScoped<ListRevokedClientsQueryHandler>()
            .AddScoped<
                IQueryHandler<ListRevokedClientsQuery, Result<IReadOnlyList<RevokedClientEntry>, ListClientsError>>,
                ListRevokedClientsQueryHandler>()
            .Replace(ServiceDescriptor.Singleton<IRevokedClientSource, LocalRevokedClientSource>());
    }

    /// <summary>
    /// Spec 328 (#2629): registers <see cref="WebhookIntegrationRevokedFailurePolicy"/> so a
    /// Keycloak outage retries the webhook-client revocation on a cooldown ladder instead of
    /// dead-lettering after Wolverine's default three immediate attempts.
    ///
    /// <para>
    /// A named method rather than an inline lambda (unlike
    /// <c>LayoutCompositionInfrastructureModule</c>'s <c>WallSceneSwitchFailurePolicy</c>
    /// registration): <c>WebhookIntegrationRevokedFailurePolicyTests</c> calls this exact method to
    /// configure its in-process discovery (plan.md §4/§5.1), so deleting the
    /// <c>Policies.Add</c> call below fails that test rather than leaving it green.
    /// </para>
    /// </summary>
    public static void ConfigureMessageHandling(WolverineOptions options)
    {
        Ensure.That(options).IsNotNull();

        options.Policies.Add<WebhookIntegrationRevokedFailurePolicy>();
        // Disabling a client twice changes nothing.
        options.Policies.Add(new DatabaseOutagePolicy(typeof(WebhookIntegrationRevokedV1), typeof(WebhookClientRaceDisableFailed)));
    }

    /// <summary>
    /// Registers the Keycloak Admin REST client on its own, without the rest of
    /// Identity's infrastructure. The base URL comes from the Aspire-injected
    /// <c>ConnectionStrings:keycloak</c>; the client id and either a secret or a
    /// private key are configuration values, so a host can present a different
    /// service account than Identity's own.
    ///
    /// <para>
    /// Public because <c>MigrationRunner</c> composes it (spec 019): event
    /// partitions are provisioned per fab, and the fabs come from the realm's
    /// group tree. It presents the <c>migration-runner</c> credential, which
    /// authenticates by a signed JWT over a private key and holds no secret
    /// (ADR-0186). It holds <c>query-groups</c>, <c>view-users</c> and
    /// <c>manage-realm</c> (the realm default-role migration needs the last),
    /// and is denied every client-administration scope by a fine-grained
    /// permission. This is a composition root reusing Identity's client — not a
    /// bounded context reaching into another, which <c>BoundaryTests</c> forbids
    /// and would catch.
    /// </para>
    /// </summary>
    public static IHostApplicationBuilder AddKeycloakAdminClient(this IHostApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        builder.Services.AddOptions<KeycloakAdminOptions>()
            .Bind(builder.Configuration.GetSection(KeycloakAdminOptions.SectionName))
            .Configure<IConfiguration>((opts, config) =>
            {
                opts.BaseUrl = config.KeycloakBaseUrl(KeycloakResourceName);
            });

        // The handler goes on the admin client and deliberately not on the token
        // provider's own client: the provider is what mints the token the handler
        // attaches, so applying it to both would have the mint authorise itself.
        builder.Services.AddTransient<KeycloakAdminAuthorizationHandler>();
        // The mint is an idempotent POST — a second token supersedes the first —
        // so it keeps its retries (ADR-0143). The admin client below does not:
        // creating a Keycloak client and rotating a secret are both POSTs that a
        // retry would duplicate, which is what ADR-0142 exists to handle.
        builder.Services.AddHttpClient(KeycloakAdminTokenProvider.HttpClientName, ConfigureHttpClient)
            .RetryEveryMethod();
        // No RetryEveryMethod() here, unlike the secret mint above: a retry resends the same
        // form, hence the same signed assertion and jti, and Keycloak refuses a reused jti as
        // a replay (ADR-0186). The default pipeline leaves a POST at one attempt (ADR-0143).
        builder.Services.AddHttpClient(KeycloakAdminTokenProvider.AssertionHttpClientName, ConfigureHttpClient);
        builder.Services.AddSingleton<KeycloakAdminTokenProvider>();
        // Nested mint: this handler mints a token inside each attempt of this client's
        // pipeline, so a Keycloak outage multiplies calls; see UpstreamAuthority for what
        // that costs and why it is accepted.
        // This client and its mint share Keycloak's authority, so one breaker: while it
        // is half-open the call can take the only probe, the nested mint is refused, and the
        // breaker can close without Keycloak having been asked anything.
        builder.Services.AddHttpClient<HttpKeycloakAdminClient>(ConfigureHttpClient)
            .AddHttpMessageHandler<KeycloakAdminAuthorizationHandler>();
        builder.Services.AddScoped<IKeycloakAdminClient>(sp => sp.GetRequiredService<HttpKeycloakAdminClient>());

        return builder;
    }

    private static void ConfigureHttpClient(IServiceProvider sp, HttpClient client)
    {
        var opts = sp.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<KeycloakAdminOptions>>().Value;
        // S1075 reads the trailing-slash char as a hardcoded path delimiter; this
        // normalises a URI base address for relative joins, not a file path.
#pragma warning disable S1075
        var baseUrl = opts.BaseUrl.EndsWith('/') ? opts.BaseUrl : opts.BaseUrl + '/';
#pragma warning restore S1075
        client.BaseAddress = new Uri(baseUrl);

        // HttpClient.Timeout wraps the entire handler chain, retries included, so
        // it is not a per-attempt cap — it is a ceiling over the whole resilience
        // pipeline. At the 10 s it used to hold, a Keycloak slow enough to be
        // worth retrying spent the entire budget on the first attempt and the
        // configured retries never ran: the client looked resilient and behaved
        // like it had none. The per-attempt cap it was reaching for already
        // exists, at the same 10 s, inside the standard handler ServiceDefaults
        // applies; the pipeline's own 30 s total budget bounds the retries.
        client.Timeout = Timeout.InfiniteTimeSpan;
    }

}
