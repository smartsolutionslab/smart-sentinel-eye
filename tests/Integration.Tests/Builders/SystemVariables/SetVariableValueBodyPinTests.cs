using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

[Trait("Category", "FixtureLogic")]
public sealed class SetVariableValueBodyPinTests
{
    [Fact]
    public void The_set_value_body_as_written_today_serialises_to_the_value_string_only()
    {
        var value = "82.5";

        // Row A: tests/Integration.Tests/Fixtures/VariableRequests.cs:46 at the base (JsonContent.Create, Web options).
        // The same shape: SystemVariableLifecycleIntegrationTests.cs:140, :160, :220 (PutAsJsonAsync) and :240,
        // ResolvedTextReachesItsFabTests.cs:489.
        var rowA = new { value };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"value":"82.5"}""");
    }
}
