using System.Globalization;
using System.Text.Json;
using SmartSentinelEye.Shared.Contracts.SystemVariables;

namespace SmartSentinelEye.Shared.Contracts.Tests;

public class SystemVariableValueRequestedV1Tests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-05-28T08:14:33.040Z", CultureInfo.InvariantCulture);
    private static readonly EventMetadata TestMetadata = new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa"),
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture),
        null,
        null);

    [Fact]
    public void Exposes_every_field_via_the_positional_constructor()
    {
        var causing = Guid.CreateVersion7();
        SystemVariableValueRequestedV1 evt = new("oeeLine1", "82.5", Moment, causing, Metadata: TestMetadata);

        evt.Name.ShouldBe("oeeLine1");
        evt.Value.ShouldBe("82.5");
        evt.RequestedAt.ShouldBe(Moment);
        evt.CausingEventIdentifier.ShouldBe(causing);
    }

    [Fact]
    public void Implements_IIntegrationEvent_so_Wolverine_can_route_it()
    {
        SystemVariableValueRequestedV1 evt = new("x", "1", Moment, Guid.CreateVersion7(), Metadata: TestMetadata);
        evt.ShouldBeAssignableTo<IIntegrationEvent>();
    }

    [Fact]
    public void Records_with_the_same_payload_are_equal()
    {
        var causing = Guid.CreateVersion7();
        SystemVariableValueRequestedV1 a = new("x", "1", Moment, causing, Metadata: TestMetadata);
        SystemVariableValueRequestedV1 b = new("x", "1", Moment, causing, Metadata: TestMetadata);

        a.ShouldBe(b);
        a.GetHashCode().ShouldBe(b.GetHashCode());
    }

    [Fact]
    public void JSON_round_trip_preserves_every_field()
    {
        SystemVariableValueRequestedV1 original =
            new("oeeLine1", "82.5", Moment, Guid.CreateVersion7(), Metadata: TestMetadata);

        var json = JsonSerializer.Serialize(original);
        var deserialized =
            JsonSerializer.Deserialize<SystemVariableValueRequestedV1>(json)!;

        deserialized.ShouldBe(original);
    }

    private sealed record FiveMemberReader(
        string Name,
        string Value,
        DateTimeOffset RequestedAt,
        Guid CausingEventIdentifier,
        EventMetadata Metadata);

    [Fact]
    public void An_omitted_rule_is_null()
    {
        SystemVariableValueRequestedV1 evt = new("x", "1", Moment, Guid.CreateVersion7(), Metadata: TestMetadata);

        evt.Rule.ShouldBeNull();
    }

    [Fact]
    public void JSON_round_trip_preserves_the_rule()
    {
        var rule = Guid.CreateVersion7();
        SystemVariableValueRequestedV1 original =
            new("oeeLine1", "82.5", Moment, Guid.CreateVersion7(), TestMetadata, rule);

        var deserialized = JsonSerializer.Deserialize<SystemVariableValueRequestedV1>(
            JsonSerializer.Serialize(original))!;

        deserialized.Rule.ShouldBe(rule);
        deserialized.ShouldBe(original);
    }

    [Fact]
    public void JSON_without_the_rule_deserializes_with_a_null_rule_and_every_other_field_intact()
    {
        var causing = Guid.CreateVersion7();
        var json = JsonSerializer.Serialize(
            new FiveMemberReader("oeeLine1", "82.5", Moment, causing, TestMetadata));

        var deserialized = JsonSerializer.Deserialize<SystemVariableValueRequestedV1>(json)!;

        deserialized.Rule.ShouldBeNull();
        deserialized.ShouldBe(new SystemVariableValueRequestedV1("oeeLine1", "82.5", Moment, causing, TestMetadata));
    }

    [Fact]
    public void JSON_with_the_rule_deserializes_into_the_five_member_reader_of_before()
    {
        var causing = Guid.CreateVersion7();
        SystemVariableValueRequestedV1 written =
            new("oeeLine1", "82.5", Moment, causing, TestMetadata, Guid.CreateVersion7());

        var older = JsonSerializer.Deserialize<FiveMemberReader>(JsonSerializer.Serialize(written))!;

        older.ShouldBe(new FiveMemberReader("oeeLine1", "82.5", Moment, causing, TestMetadata));
    }
}
