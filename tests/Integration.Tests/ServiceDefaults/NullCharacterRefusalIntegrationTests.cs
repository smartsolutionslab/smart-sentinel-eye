using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Integration.Tests.SystemVariables;

namespace SmartSentinelEye.Integration.Tests.ServiceDefaults;

/// <summary>
/// PostgreSQL stores no U+0000, so a text carrying one must be refused at the boundary.
/// </summary>
[Collection(AspireCollection.Name)]
public class NullCharacterRefusalIntegrationTests(AspireFixture aspire)
{
    private const string Poisoned = "a\0b";

    [Fact]
    public async Task A_camera_name_and_a_name_filter_carrying_it_are_refused()
    {
        using var cameras = await aspire.CreateAdminClientAsync("camera-catalog");

        await ShouldBeRefusedAsync(
            await cameras.PostAsJsonAsync(
                "/cameras?fabId=munich", new RegisterCameraBodyBuilder().WithName(Poisoned).Build()),
            "CAMERA_INVALID_REQUEST");
        await ShouldBeRefusedAsync(await cameras.GetAsync("/cameras?name=a%00b"), "CAMERA_INVALID_REQUEST");
    }

    [Fact]
    public async Task A_layout_name_and_a_wall_name_carrying_it_are_refused()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");

        await ShouldBeRefusedAsync(
            await layouts.PostAsJsonAsync(
                "/layouts?fabId=munich", new CreateLayoutBodyBuilder().WithName(Poisoned).Build()),
            "LAYOUT_INVALID_INPUT");
        await ShouldBeRefusedAsync(
            await layouts.PostAsJsonAsync(
                "/walls?fabId=munich",
                new CreateWallBodyBuilder().WithName(Poisoned).WithScenes(Guid.CreateVersion7()).Build()),
            "WALL_INVALID_INPUT");
    }

    [Fact]
    public async Task An_overlay_name_and_an_element_text_carrying_it_are_refused()
    {
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");

        await ShouldBeRefusedAsync(
            await overlays.PostAsJsonAsync("/overlays", new CreateOverlayBodyBuilder().WithName(Poisoned).Build()),
            "OVERLAY_INVALID_INPUT");
        await ShouldBeRefusedAsync(
            await overlays.PostAsJsonAsync(
                "/overlays",
                new CreateOverlayBodyBuilder()
                    .WithName($"Nul-{Guid.NewGuid():N}")
                    .WithElements(new OverlayElementBodyBuilder().WithText(Poisoned).Build())
                    .Build()),
            "OVERLAY_INVALID_INPUT");
    }

    [Fact]
    public async Task Variable_labels_and_values_carrying_it_are_refused()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = $"nul{Guid.NewGuid():N}"[..16];

        await ShouldBeRefusedAsync(
            await variables.PostAsJsonAsync(
                "/system-variables?fabId=munich",
                new DefineVariableBodyBuilder()
                    .WithName(name).WithType("Boolean").WithInitialValue("true")
                    .WithTruthyLabel(Poisoned).WithFalsyLabel("No")
                    .Build()),
            "VARIABLE_INVALID_INPUT");

        var defined = await variables.PostAsJsonAsync(
            "/system-variables?fabId=munich",
            new DefineVariableBodyBuilder().WithName(name).WithType("String").WithInitialValue("ok").Build());
        defined.EnsureSuccessStatusCode();

        await ShouldBeRefusedAsync(
            await VariableRequests.SetValueAsync(variables, name, Poisoned), "VARIABLE_TYPE_MISMATCH");
    }

    [Fact]
    public async Task A_rule_predicate_and_value_expression_carrying_it_are_refused()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");

        await ShouldBeRefusedAsync(
            await rules.PostAsJsonAsync(
                "/rules?fabId=munich", new CreateRuleBodyBuilder().WithPredicate(Poisoned).Build()),
            "RULE_INVALID_INPUT");
        await ShouldBeRefusedAsync(
            await rules.PostAsJsonAsync(
                "/rules?fabId=munich", new CreateRuleBodyBuilder().WithValueExpression(Poisoned).Build()),
            "RULE_INVALID_INPUT");
    }

    [Fact]
    public async Task An_audit_resource_filter_carrying_it_is_refused()
    {
        using var audit = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", "admin@munich.test", SeededCredentials.AdminMunich);

        await ShouldBeRefusedAsync(await audit.GetAsync("/audit?resourceIdentifier=a%00b"), "AUDIT_INVALID_INPUT");
    }

    private static async Task ShouldBeRefusedAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body);
        JsonElement.Parse(body).GetProperty("title").GetString().ShouldBe(code);
    }
}
