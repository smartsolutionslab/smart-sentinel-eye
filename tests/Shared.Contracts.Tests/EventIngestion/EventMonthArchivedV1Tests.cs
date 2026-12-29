using System.Globalization;
using System.Text.Json;
using SmartSentinelEye.Shared.Contracts.EventIngestion;

namespace SmartSentinelEye.Shared.Contracts.Tests.EventIngestion;

public class EventMonthArchivedV1Tests
{
    private static readonly DateTimeOffset MonthStart =
        DateTimeOffset.Parse("2026-05-01T00:00:00Z", CultureInfo.InvariantCulture);

    private static readonly EventMetadata TestMetadata = new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa"),
        DateTimeOffset.Parse("2026-08-30T08:00:00Z", CultureInfo.InvariantCulture),
        "munich",
        null);

    private static EventMonthArchivedV1 Archived() => new(
        "munich",
        MonthStart,
        MonthStart.AddMonths(1),
        2_600_000_000,
        "event-archive",
        "fab=munich/year=2026/month=05",
        TestMetadata);

    [Fact]
    public void Implements_IIntegrationEvent_so_Wolverine_can_route_it() =>
        Archived().ShouldBeAssignableTo<IIntegrationEvent>();

    [Fact]
    public void JSON_round_trip_preserves_every_field_even_a_count_beyond_32_bits()
    {
        var json = JsonSerializer.Serialize(Archived());

        JsonSerializer.Deserialize<EventMonthArchivedV1>(json).ShouldBe(Archived());
    }
}
