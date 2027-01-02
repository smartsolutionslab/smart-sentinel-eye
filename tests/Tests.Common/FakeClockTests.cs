using System.Globalization;
using SmartSentinelEye.Tests.Common.Fakes;

namespace SmartSentinelEye.Tests.Common;

public class FakeClockTests
{
    private static readonly DateTimeOffset Start =
        DateTimeOffset.Parse("2026-05-28T08:14:33Z", CultureInfo.InvariantCulture);

    [Fact]
    public void It_stands_still_at_the_moment_it_was_given()
    {
        FakeClock clock = new(Start);

        clock.UtcNow.ShouldBe(Start);
        clock.UtcNow.ShouldBe(Start);
    }

    [Fact]
    public void Advancing_moves_it_by_exactly_that_much_each_time()
    {
        FakeClock clock = new(Start);

        clock.Advance(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(1));

        clock.UtcNow.ShouldBe(Start.AddSeconds(65));
    }
}
