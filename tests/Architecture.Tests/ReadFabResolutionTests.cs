using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using SmartSentinelEye.ServiceDefaults.Authorization;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Which fabs a read spans, asked of every context's own binding: a group that is no
/// fab name costs the caller that group only, and a caller left with none is refused.
/// </summary>
public class ReadFabResolutionTests
{
    // "x" is a group name no context accepts as a fab.
    private const string UnusableGroup = "x";

    public static TheoryData<string, string, string, string> Contexts => new()
    {
        { "Automation", "RulesEndpoints", "RULE_INVALID_INPUT", "None of your fab group memberships is a usable fab identifier." },
        { "CameraCatalog", "CameraEndpoints", "CAMERA_FAB_REQUIRED", "None of your fab groups is a usable fab name." },
        { "EventIngestion", "EventIngestionFabResolution", "EVENT_FAB_REQUIRED", "None of your fab groups is a usable fab name." },
        { "Identity", "IdentityFabResolution", "PROBE_CODE", "None of your fab groups is a usable fab name." },
        { "LayoutComposition", "LayoutCompositionFabResolution", "LAYOUT_FAB_REQUIRED", "None of your fab groups is a usable fab name." },
        { "StreamDistribution", "StreamEndpoints", "STREAM_FAB_UNUSABLE", "None of your fab groups is a usable fab name." },
        { "SystemVariables", "SystemVariableEndpoints", "VARIABLE_FAB_REQUIRED", "None of your fab groups is a usable fab name." },
    };

    [Theory]
    [MemberData(nameof(Contexts))]
    public async Task A_group_that_is_no_fab_name_is_left_out_and_the_others_are_read(
        string context, string holder, string code, string detail)
    {
        var resolution = await ResolveAsync(context, holder, code, fabId: "", "munich", UnusableGroup, "dresden");

        resolution.Fabs.ShouldBe(["munich", "dresden"], $"{context} ({code}, {detail})");
        resolution.Refusal.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public async Task A_caller_with_no_usable_fab_name_is_refused_with_the_contexts_own_code(
        string context, string holder, string code, string detail)
    {
        var resolution = await ResolveAsync(context, holder, code, fabId: "", UnusableGroup);

        var problem = resolution.Refusal.ShouldNotBeNull().ProblemDetails;
        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
        problem.Title.ShouldBe(code);
        problem.Detail.ShouldBe(detail);
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public async Task Naming_a_held_fab_reads_only_that_one(string context, string holder, string code, string detail)
    {
        var resolution = await ResolveAsync(context, holder, code, fabId: "dresden", "munich", "dresden");

        resolution.Fabs.ShouldBe(["dresden"], $"{context} ({code}, {detail})");
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public async Task Naming_a_fab_the_caller_does_not_hold_is_refused(
        string context, string holder, string code, string detail)
    {
        await Should.ThrowAsync<FabAuthorizationException>(
            () => ResolveAsync(context, holder, code, fabId: "berlin", "munich", "dresden"), $"{context} ({detail})");
    }

    private static async Task<(IReadOnlyList<string> Fabs, ProblemHttpResult? Refusal)> ResolveAsync(
        string context, string holder, string code, string fabId, params string[] groups)
    {
        var assembly = Assembly.Load($"SmartSentinelEye.{context}.Api");
        var resolve = assembly.GetType($"SmartSentinelEye.{context}.Api.{holder}", throwOnError: true)!
            .GetMethod("ResolveReadFabsAsync", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .ShouldNotBeNull($"{holder} no longer binds the read-fab resolution");

        var user = InProcessEndpointDriver.Operator(Guid.CreateVersion7(), groups);
        DefaultFabAuthorizationGuard guard = new();

        // Identity's binding serves three endpoints, so it takes the code and carries the caller in a record.
        object[] arguments = resolve.GetParameters()[0].ParameterType == typeof(ClaimsPrincipal)
            ? [user, fabId, guard, CancellationToken.None]
            : [Activator.CreateInstance(resolve.GetParameters()[0].ParameterType, user, fabId)!, guard, code, CancellationToken.None];

        var task = (Task)resolve.Invoke(null, arguments)!;
        await task;

        dynamic result = ((dynamic)task).Result;
        if (!(bool)result.IsSuccess)
        {
            return ([], (ProblemHttpResult)result.Error);
        }

        List<string> fabs = [];
        foreach (var fab in result.Value)
        {
            fabs.Add((string)fab.Value);
        }

        return (fabs, null);
    }
}
