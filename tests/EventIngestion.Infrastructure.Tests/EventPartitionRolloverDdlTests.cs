using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class EventPartitionRolloverDdlTests
{
    [Fact]
    public void Ensures_this_month_and_the_two_after()
    {
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich", new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        ddl.ShouldBe(
            [
                "CREATE TABLE IF NOT EXISTS \"events_munich_202612\" PARTITION OF \"events_munich\" FOR VALUES FROM ('2026-12-01 00:00:00+00') TO ('2027-01-01 00:00:00+00');",
                "CREATE TABLE IF NOT EXISTS \"events_munich_202701\" PARTITION OF \"events_munich\" FOR VALUES FROM ('2027-01-01 00:00:00+00') TO ('2027-02-01 00:00:00+00');",
                "CREATE TABLE IF NOT EXISTS \"events_munich_202702\" PARTITION OF \"events_munich\" FOR VALUES FROM ('2027-02-01 00:00:00+00') TO ('2027-03-01 00:00:00+00');",
            ]);
    }

    [Fact]
    public void The_last_day_of_a_month_still_starts_at_that_month_and_turns_the_year()
    {
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich", new(2026, 11, 30, 23, 59, 59, TimeSpan.Zero));

        ddl.Count.ShouldBe(3);
        ddl[0].ShouldContain("\"events_munich_202611\"");
        ddl[1].ShouldContain("\"events_munich_202612\"");
        ddl[2].ShouldContain("\"events_munich_202701\"");
        ddl[2].ShouldContain("FOR VALUES FROM ('2027-01-01 00:00:00+00') TO ('2027-02-01 00:00:00+00')");
    }

    [Fact]
    public void An_instant_with_an_offset_is_read_in_utc()
    {
        // 2027-02-01T00:30+01:00 is 2027-01-31T23:30Z, so it is still January.
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich", new(2027, 2, 1, 0, 30, 0, TimeSpan.FromHours(1)));

        ddl.Count.ShouldBe(3);
        ddl[0].ShouldContain("\"events_munich_202701\"");
        ddl[1].ShouldContain("\"events_munich_202702\"");
        ddl[2].ShouldContain("\"events_munich_202703\"");
    }

    [Fact]
    public void Bounds_are_explicit_utc_instants_so_the_session_time_zone_cannot_move_them()
    {
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich", new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        ddl[0].ShouldEndWith("FROM ('2026-12-01 00:00:00+00') TO ('2027-01-01 00:00:00+00');");
    }

    /// <summary>Thailand counts years from 543 BC; the Umm al-Qura calendar of Saudi Arabia also has other months.</summary>
    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void The_name_of_a_month_does_not_depend_on_the_servers_culture(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

            var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
                "events_munich", new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

            ddl[0].ShouldContain("\"events_munich_202612\"");
            ddl[1].ShouldContain("\"events_munich_202701\"");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Quotes_a_kebab_style_fab_partition()
    {
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich-north", new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        ddl[0].ShouldContain("\"events_munich-north_202612\"");
        ddl[0].ShouldContain("PARTITION OF \"events_munich-north\"");
    }

    [Fact]
    public void Issues_only_create_if_not_exists()
    {
        var ddl = EventPartitionRollover.BuildMonthlyPartitionDdl(
            "events_munich", new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        ddl.ShouldNotBeEmpty();
        foreach (var statement in ddl)
        {
            statement.ShouldStartWith("CREATE TABLE IF NOT EXISTS");
            statement.ShouldNotContain("DROP");
            statement.ShouldNotContain("DETACH");
            statement.ShouldNotContain("TRUNCATE");
        }
    }

    [Fact]
    public void The_lock_wait_is_bounded_well_below_the_event_to_overlay_leg()
    {
        // A queued ACCESS EXCLUSIVE request blocks every later insert on the fab,
        // so the wait must stay far under the 200 ms event-to-overlay leg.
        var statement = typeof(EventPartitionRollover)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(string))
            .Select(field => field.GetRawConstantValue() as string)
            .SingleOrDefault(value => value is not null && value.Contains("lock_timeout", StringComparison.OrdinalIgnoreCase));

        statement.ShouldNotBeNull("the rollover no longer sets a lock_timeout");
        var match = Regex.Match(statement, @"lock_timeout\s*=\s*'?(\d+)\s*(ms|s)?'?", RegexOptions.IgnoreCase);
        match.Success.ShouldBeTrue($"cannot read a duration from: {statement}");
        var amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var milliseconds = match.Groups[2].Value.Equals("s", StringComparison.OrdinalIgnoreCase) ? amount * 1000 : amount;

        milliseconds.ShouldBeLessThanOrEqualTo(100, $"lock_timeout is {milliseconds} ms");
    }
}
