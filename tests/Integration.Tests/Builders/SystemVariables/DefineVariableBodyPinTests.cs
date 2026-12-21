using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

[Trait("Category", "FixtureLogic")]
public sealed class DefineVariableBodyPinTests
{
    [Fact]
    public void The_define_body_with_an_initial_value_and_null_labels_as_written_today_serialises_the_labels_as_json_null()
    {
        var name = "v-fixed";

        // Row A: tests/Integration.Tests/SystemVariables/MovedSnapshotAndResolveRoutesIntegrationTests.cs:38 at the base.
        // The same shape with another type or value: :71, ResolveOverlayTextTests.cs:285 (DefineNumberAsync, initialValue a parameter),
        // SystemVariableLifecycleIntegrationTests.cs:267, VariableResidueCleanupTests.cs:73, NFR_VariableResolutionLatencyTests.cs:155,
        // ResolvedTextReachesItsFabTests.cs:465 and :514, VersionSurvivesARestartTests.cs:273, ShadowedVariableNameIntegrationTests.cs:74
        // (type "String"), ReverseIndexSeedCredentialTests.cs:210 (type "String", sent through JsonContent.Create) and
        // VariableFabResolutionIntegrationTests.cs:206.
        var rowA = new
        {
            name,
            type = "Number",
            initialValue = "42",
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Number","initialValue":"42",""" +
                "\"truthyLabel\":null,\"falsyLabel\":null}");
    }

    [Fact]
    public void The_define_body_without_an_initial_value_as_written_today_serialises_the_initial_value_as_json_null()
    {
        var name = "v-fixed";

        // Row A: tests/Integration.Tests/SystemVariables/TwoPlaceholdersInOneLabelTests.cs:157 at the base.
        // The same shape: ResolveOverlayTextTests.cs:297 (DefineUnsetNumberAsync).
        var rowA = new
        {
            name,
            type = "Number",
            initialValue = (string?)null,
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Number","initialValue":null,""" +
                "\"truthyLabel\":null,\"falsyLabel\":null}");
    }

    [Fact]
    public void The_define_body_for_a_boolean_as_written_today_serialises_both_labels_as_strings()
    {
        var name = "v-fixed";
        var initialValue = "true";
        var truthyLabel = "Running";
        var falsyLabel = "Stopped";

        // Row A: tests/Integration.Tests/SystemVariables/ResolveOverlayTextTests.cs:317 at the base (DefineBooleanAsync).
        var rowA = new
        {
            name,
            type = "Boolean",
            initialValue,
            truthyLabel,
            falsyLabel,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Boolean","initialValue":"true",""" +
                "\"truthyLabel\":\"Running\",\"falsyLabel\":\"Stopped\"}");
    }
}
