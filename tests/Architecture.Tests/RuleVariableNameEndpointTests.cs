using System.Security.Claims;
using System.Text.Json;
using SmartSentinelEye.Automation.Domain.Rule;

namespace SmartSentinelEye.Architecture.Tests;

public class RuleVariableNameEndpointTests
{
    private const string BadRequestType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";

    private const string VariableNameRefusal =
        "variableName: must start with a letter and contain only letters, digits, and underscores (Parameter 'variableName')";

    private static readonly Guid Subject = new("0190a0f0-0000-7000-8000-000000000001");

    [Fact]
    public async Task Create_refuses_a_variable_name_containing_the_action_separator_and_stores_nothing()
    {
        await using var host = new AutomationEndpointHost();

        var response = await CreateAsync(host, Caller("dresden"), Body(variableName: "line|1", valueExpression: "1"));

        response.Status.ShouldBe(400);
        response.Body.ShouldBe(AutomationEndpointHost.Problem(400, "RULE_INVALID_INPUT", VariableNameRefusal, BadRequestType));
        host.Rules.VerifyNoOtherCalls();
    }

    private static ClaimsPrincipal Caller(params string[] fabs) => AutomationEndpointHost.Operator(Subject, fabs);

    private static string Body(string variableName, string valueExpression) =>
        JsonSerializer.Serialize(new
        {
            name = "line-alarm",
            triggerSource = "plc",
            triggerKind = "PlcCycleStart",
            predicate = "$.payload.cycleTime <= 30",
            actionType = "SetVariableValue",
            variableName,
            valueExpression,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)null,
            sceneTarget = (string?)null,
            targetLayoutIdentifier = (Guid?)null,
        });

    private static Task<AutomationEndpointHost.HostResponse> CreateAsync(
        AutomationEndpointHost host,
        ClaimsPrincipal user,
        string body) =>
        host.SendAsync("POST", "/rules/", user, bodyJson: body);
}
