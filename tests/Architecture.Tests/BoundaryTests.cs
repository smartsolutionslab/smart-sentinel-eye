using System.Collections.Frozen;
using System.Reflection;
using NetArchTest.Rules;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Enforces the inter-context isolation rule from ADR-0027 / ADR-0044:
/// no bounded context references another context's projects directly.
/// Documented exceptions live in <see cref="AllowedCrossContext"/> as
/// a data table — adding a new carve-out is a one-line edit there, no
/// code in the predicate to thread through.
/// </summary>
public class BoundaryTests
{
    private static readonly string[] AllContexts =
    [
        "SmartSentinelEye.CameraCatalog",
        "SmartSentinelEye.StreamDistribution",
        "SmartSentinelEye.LayoutComposition",
        "SmartSentinelEye.SystemVariables",
        "SmartSentinelEye.EventIngestion",
        "SmartSentinelEye.OverlayDesigner",
        "SmartSentinelEye.Automation",
        "SmartSentinelEye.Identity",
        "SmartSentinelEye.AuditObservability",
    ];

    /// <summary>
    /// Documented cross-context allow-rules. Keys are
    /// <c>(consumer, layer)</c>; values are the foreign context prefixes
    /// the consumer is allowed to reference from that layer.
    ///
    /// <para>
    /// Currently empty: every context communicates only via
    /// <c>Shared.Contracts</c>. The former OverlayDesigner / SystemVariables
    /// → LayoutComposition.Domain bridges (for <c>ILayoutLifecycleBroadcaster</c>)
    /// were removed — those contexts now publish integration events that
    /// LayoutComposition (the SignalR hub owner) subscribes to and relays.
    /// </para>
    /// </summary>
    private static readonly FrozenDictionary<(string Consumer, string Layer), string[]> AllowedCrossContext =
        new Dictionary<(string, string), string[]>().ToFrozenDictionary();

    [Theory]
    [InlineData("SmartSentinelEye.CameraCatalog")]
    [InlineData("SmartSentinelEye.StreamDistribution")]
    [InlineData("SmartSentinelEye.LayoutComposition")]
    [InlineData("SmartSentinelEye.SystemVariables")]
    [InlineData("SmartSentinelEye.EventIngestion")]
    [InlineData("SmartSentinelEye.OverlayDesigner")]
    [InlineData("SmartSentinelEye.Automation")]
    [InlineData("SmartSentinelEye.Identity")]
    [InlineData("SmartSentinelEye.AuditObservability")]
    public void Context_does_not_reference_other_contexts(string contextPrefix)
    {
        foreach (var layer in new[] { "Domain", "Application", "Infrastructure", "Api" })
        {
            var assemblyName = $"{contextPrefix}.{layer}";
            var assembly = Assembly.Load(assemblyName);

            var allowed = AllowedCrossContext.TryGetValue((contextPrefix, layer), out var carved)
                ? carved
                : [];
            string[] foreignContexts = [.. AllContexts
                .Where(c => c != contextPrefix)
                .Where(c => !allowed.Contains(c))];

            var result = Types
                .InAssembly(assembly)
                .Should()
                .NotHaveDependencyOnAny(foreignContexts)
                .GetResult();

            result.IsSuccessful.ShouldBeTrue(
                $"{assemblyName} has forbidden cross-context dependencies: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
        }
    }

    /// <summary>
    /// Spec 019: event partitions are provisioned per fab and the fabs come from
    /// Keycloak, which belongs to Identity. EventIngestion must not learn that.
    ///
    /// <para>
    /// The seam is <c>IProvisionedFabSource</c>, declared in EventIngestion and
    /// implemented in <c>MigrationRunner</c> — a composition root rather than a
    /// bounded context, and the one component allowed to know both halves.
    /// This test states the property the design rests on: if the implementation
    /// is ever moved into EventIngestion, the theory above fails, and the fix is
    /// to move it back rather than to carve an entry into
    /// <see cref="AllowedCrossContext"/>.
    /// </para>
    /// </summary>
    [Fact]
    public void The_keycloak_backed_fab_source_lives_outside_every_bounded_context()
    {
        var migrationRunner = Assembly.Load("SmartSentinelEye.MigrationRunner");

        var adapter = migrationRunner.GetType(
            "SmartSentinelEye.MigrationRunner.KeycloakProvisionedFabSource");

        adapter.ShouldNotBeNull(
            "the Keycloak-backed IProvisionedFabSource must live in MigrationRunner: it is the "
            + "only component that may reference both Identity and EventIngestion.");

        var eventIngestion = Assembly.Load("SmartSentinelEye.EventIngestion.Infrastructure");
        var result = Types
            .InAssembly(eventIngestion)
            .Should()
            .NotHaveDependencyOn("SmartSentinelEye.Identity")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            "EventIngestion.Infrastructure reached into Identity to find the fabs: "
            + string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>()));
    }

    /// <summary>The access to the archive store knows objects, not what a context keeps in them (ADR-0213).</summary>
    [Fact]
    public void The_archive_store_refers_to_no_bounded_context()
    {
        var result = Types
            .InAssembly(Assembly.Load("SmartSentinelEye.Shared.ArchiveStore"))
            .Should()
            .NotHaveDependencyOnAny(AllContexts)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"Shared.ArchiveStore depends on a context: {string.Join(", ", result.FailingTypeNames ?? [])}");

        // A reference nobody uses yet does not reach the assembly.
        var project = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "Shared.ArchiveStore", "SmartSentinelEye.Shared.ArchiveStore.csproj"));
        AllContexts.Where(context => project.Contains($"{context}.", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    /// <summary>Read from the project files, because a reference nobody uses yet does not reach the assembly.</summary>
    [Fact]
    public void Only_the_infrastructure_of_the_two_archiving_contexts_refers_to_the_archive_store()
    {
        string[] allowed = ["src/AuditObservability/Infrastructure/", "src/EventIngestion/Infrastructure/"];
        var source = Path.Combine(RepositoryRoot(), "src");

        var others = Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories)
            .Where(project => File.ReadAllText(project).Contains("SmartSentinelEye.Shared.ArchiveStore.csproj", StringComparison.Ordinal))
            .Select(project => Path.GetRelativePath(RepositoryRoot(), project).Replace('\\', '/'))
            .Where(project => !allowed.Any(folder => project.StartsWith(folder, StringComparison.Ordinal)));

        others.ShouldBeEmpty("every other service would carry the store's SDK (ADR-0213).");
    }

    /// <summary>
    /// ADR-0106 (#1006): the API gateway is a pure edge proxy — it reaches the
    /// context services over HTTP via Aspire service discovery, never by
    /// project reference. Its assembly must depend on no bounded context.
    /// </summary>
    [Fact]
    public void ApiGateway_references_no_bounded_context()
    {
        var gateway = Assembly.Load("SmartSentinelEye.ApiGateway");

        var result = Types
            .InAssembly(gateway)
            .Should()
            .NotHaveDependencyOnAny(AllContexts)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"ApiGateway has forbidden cross-context dependencies: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// ADR-0106 (#1006): the gateway carries only REST/CRUD traffic, so it must
    /// stay off the constitution §IV latency legs. The per-kiosk SignalR push
    /// (ADR-0152) and the WebRTC/SFU media (ADR-0011/0012) stay direct — proven
    /// structurally here by the gateway assembly depending on no SignalR or
    /// WebSocket transport. With the route table carrying only REST contexts,
    /// the event-to-overlay and media legs never traverse the gateway hop.
    /// </summary>
    [Fact]
    public void ApiGateway_does_not_sit_on_the_realtime_or_media_latency_legs()
    {
        var gateway = Assembly.Load("SmartSentinelEye.ApiGateway");

        var result = Types
            .InAssembly(gateway)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.AspNetCore.WebSockets",
                "Microsoft.AspNetCore.Http.Connections")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"ApiGateway must not touch the realtime/media transport (the §IV legs stay direct): {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 005 T095 — SystemVariables.Domain must remain free of
    /// SignalR / EF Core / Wolverine / Npgsql refs even though
    /// Application + Infrastructure use them via the bridge.
    /// </summary>
    [Fact]
    public void SystemVariables_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.SystemVariables.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"SystemVariables.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 009 T069 — AuditObservability.Domain must remain free of
    /// every infrastructure framework. The TimescaleDB hypertable and
    /// the archiver live in Infrastructure; Domain stays pure.
    /// </summary>
    [Fact]
    public void AuditObservability_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.AuditObservability.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql",
                "MQTTnet",
                "Amazon")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"AuditObservability.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 009 T070 — every concrete <c>IIntegrationEvent</c> in
    /// <c>Shared.Contracts</c> must be either covered by
    /// <c>V1ResourceMap.Default</c> or explicitly opted out via
    /// <c>V1ResourceMap.Conventions.OptOuts</c>. Catches the case
    /// where a new V1 lands without a resource pivot — the audit
    /// row would still be written but the timeline endpoint
    /// would never surface it. It asserts only that a type has
    /// <b>an</b> entry, so a wrong entry still passes (#2429) —
    /// <c>V1ResourceMapTests</c>'s mapping table is the guard that
    /// asserts which entry.
    /// </summary>
    [Fact]
    public void V1ResourceMap_covers_every_IIntegrationEvent()
    {
        var contracts = Assembly.Load("SmartSentinelEye.Shared.Contracts");
        var integrationEvent = contracts.GetType("SmartSentinelEye.Shared.Contracts.IIntegrationEvent")!;

        Type[] concreteV1s = [.. contracts.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface)
            .Where(t => integrationEvent.IsAssignableFrom(t))];

        var application = Assembly.Load("SmartSentinelEye.AuditObservability.Application");
        var mapType = application.GetType("SmartSentinelEye.AuditObservability.Application.EventHandlers.V1ResourceMap")!;
        var defaultMap = mapType.GetProperty("Default")!.GetValue(null)!;
        var mappedTypes =
            (System.Collections.IEnumerable)mapType.GetProperty("MappedTypes")!.GetValue(defaultMap)!;
        HashSet<Type> mapped = [.. mappedTypes.Cast<Type>()];
        var optOuts =
            (System.Collections.IEnumerable)mapType.GetProperty("ExplicitlyOptedOut")!.GetValue(defaultMap)!;
        HashSet<string> optedOut = [.. optOuts.Cast<string>()];

        IReadOnlyList<Type> unmapped = [.. concreteV1s
            .Where(t => !mapped.Contains(t))
            .Where(t => !optedOut.Contains(t.Name))];

        unmapped.ShouldBeEmpty(
            $"V1ResourceMap is missing entries for: {string.Join(", ", unmapped.Select(t => t.FullName))}. Add a hand-tweak in V1ResourceMap.Conventions or list the V1 in Conventions.OptOuts.");
    }

    /// <summary>
    /// Spec 009 US1 — every concrete <c>IIntegrationEvent</c> must have a
    /// <c>Handle</c> entry point on <c>IntegrationEventAuditHandler</c>.
    /// Wolverine binds RabbitMQ listeners per concretely-handled type, so a
    /// new V1 without an entry here would be silently un-audited.
    /// </summary>
    [Fact]
    public void Every_integration_event_has_an_audit_handler()
    {
        var contracts = Assembly.Load("SmartSentinelEye.Shared.Contracts");
        var integrationEvent = contracts.GetType("SmartSentinelEye.Shared.Contracts.IIntegrationEvent")!;

        Type[] concreteV1s = [.. contracts.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface)
            .Where(t => integrationEvent.IsAssignableFrom(t))];

        var application = Assembly.Load("SmartSentinelEye.AuditObservability.Application");
        var handlerType = application.GetType(
            "SmartSentinelEye.AuditObservability.Application.EventHandlers.IntegrationEventAuditHandler")!;
        HashSet<Type> handled = [.. handlerType.GetMethods()
            .Where(m => m.Name == "Handle")
            .Select(m => m.GetParameters()[0].ParameterType)];

        IReadOnlyList<Type> unhandled = [.. concreteV1s.Where(t => !handled.Contains(t))];

        unhandled.ShouldBeEmpty(
            $"IntegrationEventAuditHandler is missing a Handle overload for: {string.Join(", ", unhandled.Select(t => t.FullName))}.");
    }

    /// <summary>
    /// Spec 008 T018 — Identity.Domain must remain free of every
    /// infrastructure framework (SignalR, EF Core, Wolverine,
    /// Npgsql, MQTTnet). The Keycloak Admin REST client lives in
    /// Infrastructure; Domain stays pure.
    /// </summary>
    [Fact]
    public void Identity_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.Identity.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql",
                "MQTTnet")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"Identity.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 007 T014 — Automation.Domain must remain free of every
    /// infrastructure framework (SignalR, EF Core, Wolverine, Npgsql,
    /// MQTTnet). The AEL expression engine lives in Application; the
    /// rule cache + Wolverine subscriber live in Infrastructure;
    /// Domain stays pure.
    /// </summary>
    [Fact]
    public void Automation_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.Automation.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql",
                "MQTTnet")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"Automation.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 006 T016 — EventIngestion.Domain must remain free of every
    /// infrastructure framework (SignalR, EF Core, Wolverine, Npgsql,
    /// MQTTnet). The MQTT subscriber + DbContext live in
    /// Infrastructure; Domain stays pure.
    /// </summary>
    [Fact]
    public void EventIngestion_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.EventIngestion.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql",
                "MQTTnet")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"EventIngestion.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// T097 — the OverlayDesigner.Domain layer must remain free of
    /// SignalR / EF Core / Wolverine references even though
    /// Application + Infrastructure use them via the bridge.
    /// </summary>
    [Fact]
    public void OverlayDesigner_Domain_has_no_infrastructure_framework_dependencies()
    {
        var domain = Assembly.Load("SmartSentinelEye.OverlayDesigner.Domain");
        var result = Types
            .InAssembly(domain)
            .Should()
            .NotHaveDependencyOnAny(
                "Microsoft.AspNetCore.SignalR",
                "Microsoft.EntityFrameworkCore",
                "Wolverine",
                "Npgsql")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"OverlayDesigner.Domain depends on an infrastructure framework: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    /// <summary>
    /// Spec 008 T090 — the v1 scope catalogue is the only canonical
    /// list of <c>sse.*</c> strings. It must live in
    /// <c>ServiceDefaults</c> so every context's API layer can take
    /// a dependency on it without breaking the boundary rule. A
    /// drift where the catalogue gets duplicated inside any
    /// context's Domain / Application / Infrastructure layer is a
    /// silent split-brain bug — this test catches it.
    /// </summary>
    [Fact]
    public void Scope_catalogue_lives_in_ServiceDefaults()
    {
        var defaults = Assembly.Load("SmartSentinelEye.ServiceDefaults");
        var scope = defaults.GetType("SmartSentinelEye.ServiceDefaults.Authorization.Scope");
        scope.ShouldNotBeNull();

        foreach (var contextPrefix in AllContexts)
        {
            foreach (var layer in new[] { "Domain", "Application", "Infrastructure" })
            {
                var assemblyName = $"{contextPrefix}.{layer}";
                var assembly = Assembly.Load(assemblyName);
                Type[] localScopes = [.. assembly.GetTypes()
                    .Where(t => t.Name == "Scope" && t.Namespace?.EndsWith(".Authorization", StringComparison.Ordinal) == true)];
                localScopes.ShouldBeEmpty(
                    $"{assemblyName} defines a local Scope catalogue — must consume ServiceDefaults.Authorization.Scope instead.");
            }
        }
    }

    [Fact]
    public void Domain_layer_does_not_reference_infrastructure_frameworks()
    {
        string[] forbiddenNamespaces =
        [
            "Microsoft.EntityFrameworkCore",
            "Marten",
            "Wolverine",
            "Npgsql",
            "RabbitMQ",
            "Microsoft.AspNetCore",
        ];

        foreach (var contextPrefix in AllContexts)
        {
            var assemblyName = $"{contextPrefix}.Domain";
            var assembly = Assembly.Load(assemblyName);

            var result = Types
                .InAssembly(assembly)
                .Should()
                .NotHaveDependencyOnAny(forbiddenNamespaces)
                .GetResult();

            result.IsSuccessful.ShouldBeTrue(
                $"{assemblyName} depends on a framework forbidden in the Domain layer: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartSentinelEye.slnx")))
        {
            directory = directory.Parent;
        }

        return directory.ShouldNotBeNull("the repository root was not found").FullName;
    }
}
