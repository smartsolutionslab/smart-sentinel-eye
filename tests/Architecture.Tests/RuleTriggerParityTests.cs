using System.Reflection;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Automation refuses a rule whose trigger no event can have, but may not reference EventIngestion to ask it.
/// </summary>
public class RuleTriggerParityTests
{
    [Fact]
    public void Every_source_an_event_can_have_can_trigger_a_rule()
    {
        string[] sources = [.. typeof(Source)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(property => property.PropertyType == typeof(Source))
            .Select(property => ((Source)property.GetValue(null)!).Value)];

        sources.Length.ShouldBeGreaterThanOrEqualTo(4);
        sources.Where(source => !TriggerSource.From(source).CanMatchAnEvent()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("LineStop")]
    [InlineData("Line2Stop")]
    [InlineData("LineStöp")]
    [InlineData("L")]
    [InlineData("lineStop")]
    [InlineData("ÄndereLinie")]
    [InlineData("Line-Stop")]
    [InlineData("Line Stop")]
    [InlineData("2Line")]
    public void A_kind_can_trigger_a_rule_exactly_when_an_event_can_have_it(string kind)
    {
        var eventCanHaveIt = Record.Exception(() => Kind.From(kind)) is null;

        TriggerKind.From(kind).CanMatchAnEvent().ShouldBe(eventCanHaveIt);
    }
}
