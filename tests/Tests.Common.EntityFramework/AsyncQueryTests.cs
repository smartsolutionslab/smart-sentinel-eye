using Microsoft.EntityFrameworkCore;

namespace SmartSentinelEye.Tests.Common.EntityFramework;

public class AsyncQueryTests
{
    private static readonly string[] Cameras = ["line-4", "gate", "line-1", "yard"];

    [Fact]
    public async Task A_filtered_query_is_read_asynchronously()
    {
        var lines = await AsyncQuery.Over(Cameras)
            .Where(name => name.Contains('-'))
            .ToListAsync(TestContext.Current.CancellationToken);

        lines.ShouldBe(["line-4", "line-1"]);
    }

    [Fact]
    public async Task A_second_order_applies_within_the_first()
    {
        var ordered = await AsyncQuery.Over(Cameras)
            .OrderBy(name => name.Length)
            .ThenBy(name => name)
            .Skip(1)
            .Take(2)
            .ToListAsync(TestContext.Current.CancellationToken);

        ordered.ShouldBe(["yard", "line-1"]);
    }

    [Fact]
    public async Task A_query_for_one_value_answers_with_it()
    {
        var query = AsyncQuery.Over(Cameras);

        (await query.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(4);
        (await query.AnyAsync(name => name == "gate", TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_query_that_finds_nothing_answers_null()
    {
        var missing = await AsyncQuery.Over(Cameras)
            .SingleOrDefaultAsync(name => name == "roof", TestContext.Current.CancellationToken);

        missing.ShouldBeNull();
    }

    [Fact]
    public async Task The_collection_is_read_when_the_query_runs()
    {
        List<string> names = ["gate"];
        var query = AsyncQuery.Over(names).Where(name => name != "yard");

        names.Add("roof");

        (await query.ToListAsync(TestContext.Current.CancellationToken)).ShouldBe(["gate", "roof"]);
    }
}
