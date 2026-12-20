namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

[Trait("Category", "FixtureLogic")]
public sealed class WireRulesReaderTests
{
    [Fact]
    public void A_missing_wire_file_throws_and_names_the_path()
    {
        var act = () => WireRulesReader.Read("WireEquivalence/Samples/Absent.sample.json");

        act.ShouldThrow<Exception>().Message.ShouldContain("Absent.sample.json");
    }

    [Fact]
    public void An_unknown_top_level_key_throws_and_names_the_key()
    {
        var act = () => WireRulesReader.Read("WireEquivalence/Samples/MisspelledKey.sample.json");

        act.ShouldThrow<Exception>().Message.ShouldContain("verbatum");
    }

    [Fact]
    public void A_non_string_entry_in_absent_equals_null_throws()
    {
        var act = () => WireRulesReader.Read("WireEquivalence/Samples/NonStringAbsentEqualsNull.sample.json");

        act.ShouldThrow<Exception>();
    }

    [Fact]
    public void A_non_string_entry_in_verbatim_throws()
    {
        var act = () => WireRulesReader.Read("WireEquivalence/Samples/NonStringVerbatim.sample.json");

        act.ShouldThrow<Exception>();
    }

    [Fact]
    public void A_non_empty_sample_file_is_read_with_its_paths_as_written()
    {
        var rules = WireRulesReader.Read("WireEquivalence/Samples/Valid.sample.json");

        rules.AbsentEqualsNull.ShouldBe(["a.b"]);
        rules.Verbatim.ShouldBe(["c", "d.e"]);
    }

    [Fact]
    public void A_wire_file_that_names_its_endpoint_is_read_with_its_paths()
    {
        var rules = WireRulesReader.Read("WireEquivalence/Samples/WithEndpoint.sample.json");

        rules.AbsentEqualsNull.ShouldBe(["a.b"]);
        rules.Verbatim.ShouldBe(["c"]);
    }
}
