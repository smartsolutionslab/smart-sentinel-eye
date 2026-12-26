using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Domain.Tests.Variable;

public class VariableNameTests
{
    [Theory]
    [InlineData("oeeLine1")]
    [InlineData("currentShift")]
    [InlineData("a")]
    [InlineData("A1_b2_C3")]
    public void Accepts_valid_grammar(string value)
    {
        VariableName.From(value).Value.ShouldBe(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1leading")]      // starts with digit
    [InlineData("_underscore")]    // starts with underscore
    [InlineData("has space")]
    [InlineData("has-dash")]
    [InlineData("has.dot")]
    [InlineData("Temperatur_Ofen_ä")]
    [InlineData("ärger")]
    [InlineData("a\u0661")]
    public void Rejects_invalid_grammar(string value)
    {
        Action act = () => VariableName.From(value);
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void Rejects_names_longer_than_64_chars()
    {
        var name = "a" + new string('b', 64);
        Action act = () => VariableName.From(name);
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void Accepts_names_exactly_64_chars()
    {
        var name = "a" + new string('b', 63);
        VariableName.From(name).Value.ShouldBe(name);
    }

    [Fact]
    public void Is_case_sensitive()
    {
        var a = VariableName.From("oeeLine1");
        var b = VariableName.From("oeeline1");
        a.ShouldNotBe(b);
    }

    [Fact]
    public void A_stored_name_with_a_non_ASCII_letter_is_still_read()
    {
        VariableName.FromStored("Temperatur_Ofen_ä").Value.ShouldBe("Temperatur_Ofen_ä");
    }

    [Fact]
    public void A_stored_name_that_is_blank_is_refused()
    {
        Action act = () => VariableName.FromStored(" ");
        act.ShouldThrow<ArgumentException>();
    }
}
