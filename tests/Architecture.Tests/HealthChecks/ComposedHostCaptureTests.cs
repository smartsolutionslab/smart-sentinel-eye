using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace SmartSentinelEye.Architecture.Tests.HealthChecks;

/// <summary>
/// Spec 339 (#2571), T007. The capture-failure cases plan §6 and FR-004
/// specify: a host whose composition throws must fail loudly with the host's
/// own exception, never vacuously with zero registrations, and an entry
/// point that never reaches <c>Build()</c> must fail loudly too. Carries the
/// same <see cref="HostCaptureCollection"/> attribute as
/// <see cref="HealthCheckFailureStatusGuardTests"/>, in its own file so the
/// two test-writer tasks that produced them (T006, T007) own disjoint files
/// (plan's own note on the two tasks).
///
/// <para>
/// <b>The capture mechanism's exception path is observed, not assumed.</b>
/// <see cref="ComposedHost.Capture"/> waits on a faulted
/// <see cref="TaskCompletionSource{TResult}"/> via <c>Task.Wait(TimeSpan)</c>,
/// which rethrows as <see cref="AggregateException"/> rather than the bare
/// exception — confirmed by a scratch probe outside the repository, the same
/// kind of direct observation spec §1.2 used for the capture mechanism
/// itself. The host's own exception is <see cref="AggregateException.InnerException"/>.
/// </para>
/// </summary>
[Collection(HostCaptureCollection.Name)]
public class ComposedHostCaptureTests
{
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// FR-004: a host that cannot build fails loudly with its own exception,
    /// never vacuously with zero registrations. An empty configuration
    /// dictionary makes <c>AddBearerAuthentication</c> throw before
    /// <c>Build()</c> is reached (spec §1.3), so <c>HostBuilding</c>/<c>HostBuilt</c>
    /// never fire and the capture mechanism's own hook plays no part in this
    /// failure.
    /// </summary>
    [Fact]
    public void A_host_missing_required_configuration_fails_capture_with_its_own_exception()
    {
        var host = ServedHealthHosts.Resolve("SmartSentinelEye.Automation.Api");

        var thrown = Should.Throw<AggregateException>(() => ComposedHost.Capture(
            host.AssemblyName,
            ServedHealthHosts.ContentRootOf(host),
            new Dictionary<string, string?>(),
            configureServices: null,
            CaptureTimeout));

        thrown.InnerException.ShouldNotBeNull();
        thrown.InnerException.Message.ShouldContain("Keycloak base URL not found");
    }

    // A generated program: this assembly's own Main would run the whole suite again.
    [Fact]
    public void An_entry_point_that_returns_without_building_a_host_fails_capture()
    {
        var thrown = Should.Throw<AggregateException>(() => ComposedHost.Capture(
            LoadProgramThatReturnsAtOnce(),
            RepositorySource.Root().FullName,
            new Dictionary<string, string?>(),
            configureServices: null,
            CaptureTimeout));

        thrown.InnerException.ShouldNotBeNull();
        thrown.InnerException.Message.ShouldContain("returned without building a host");
    }

    private static string LoadProgramThatReturnsAtOnce()
    {
        const string name = "ProgramThatReturnsAtOnce";
        PersistedAssemblyBuilder assembly = new(new AssemblyName(name), typeof(object).Assembly);
        var program = assembly.DefineDynamicModule(name).DefineType("Program", TypeAttributes.Public);
        var main = program.DefineMethod(
            "Main",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            [typeof(string[])]);
        main.GetILGenerator().Emit(OpCodes.Ret);
        program.CreateType();

        var metadata = assembly.GenerateMetadata(out var instructions, out _);
        ManagedPEBuilder image = new(
            PEHeaderBuilder.CreateExecutableHeader(),
            new MetadataRootBuilder(metadata),
            instructions,
            entryPoint: MetadataTokens.MethodDefinitionHandle(main.MetadataToken));
        BlobBuilder blob = new();
        image.Serialize(blob);

        using MemoryStream stream = new(blob.ToArray());
        AssemblyLoadContext.Default.LoadFromStream(stream);
        return name;
    }
}
