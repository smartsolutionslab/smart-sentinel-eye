using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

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

    private const string WireFile = "SystemVariables/DefineVariableBody.wire.json";

    [Fact]
    public void The_define_builder_defaults_serialise_to_the_body_with_an_initial_value_and_null_labels_as_written_today()
    {
        // Row A: tests/Integration.Tests/SystemVariables/NFR_VariableResolutionLatencyTests.cs:155 at the base.
        var rowA = new
        {
            name = "v-fixed",
            type = "Number",
            initialValue = "0",
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        var rowB = new DefineVariableBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Number","initialValue":"0",""" +
                "\"truthyLabel\":null,\"falsyLabel\":null}");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_define_builder_with_every_member_set_serialises_to_the_body_with_an_initial_value_and_null_labels_as_written_today()
    {
        var name = "v-fixed";
        var rowA = new
        {
            name,
            type = "Number",
            initialValue = "42",
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        var rowB = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue("42")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_define_builder_without_an_initial_value_serialises_to_the_body_as_written_today()
    {
        var name = "v-fixed";
        var rowA = new
        {
            name,
            type = "Number",
            initialValue = (string?)null,
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        var rowB = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue((string?)null)
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Number","initialValue":null,""" +
                "\"truthyLabel\":null,\"falsyLabel\":null}");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_define_builder_for_a_boolean_serialises_to_the_body_as_written_today()
    {
        var name = "v-fixed";
        var initialValue = "true";
        var truthyLabel = "Running";
        var falsyLabel = "Stopped";
        var rowA = new
        {
            name,
            type = "Boolean",
            initialValue,
            truthyLabel,
            falsyLabel,
        };

        var rowB = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Boolean")
            .WithInitialValue(initialValue)
            .WithTruthyLabel(truthyLabel)
            .WithFalsyLabel(falsyLabel)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"v-fixed","type":"Boolean","initialValue":"true",""" +
                "\"truthyLabel\":\"Running\",\"falsyLabel\":\"Stopped\"}");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_define_body_without_the_label_members_as_written_today_omits_both_labels()
    {
        var name = "v-fixed";

        // Row A: tests/Integration.Tests/AuditObservability/CrossFabReadGuardIntegrationTests.cs:466 at the base (22f4b376).
        var rowA = new { name, type = "Number", initialValue = "1" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"v-fixed","type":"Number","initialValue":"1"}""");

        var rowB = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue("1")
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_define_body_with_null_labels_and_no_initial_value_as_written_today_omits_the_initial_value()
    {
        var name = "v-fixed";

        // Row A: tests/Integration.Tests/AuditObservability/IngestSpanMeasurement.cs:241 at the base (22f4b376).
        var rowA = new
        {
            name,
            type = "Number",
            truthyLabel = (string?)null,
            falsyLabel = (string?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"v-fixed","type":"Number","truthyLabel":null,"falsyLabel":null}""");

        var rowB = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue((string?)null)
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }
}
