using SmartSentinelEye.Tests.Common.Fakes;

namespace SmartSentinelEye.Tests.Common;

public class FakeEventBusTests
{
    private sealed record Announced(int Number);

    [Fact]
    public async Task It_keeps_events_in_the_order_they_were_published()
    {
        FakeEventBus bus = new();

        await bus.PublishAsync(new Announced(1), TestContext.Current.CancellationToken);
        await bus.PublishAsync(new Announced(2), TestContext.Current.CancellationToken);

        bus.Published.ShouldBe([new Announced(1), new Announced(2)]);
    }

    [Fact]
    public async Task What_was_read_before_a_publish_does_not_show_it()
    {
        FakeEventBus bus = new();
        var before = bus.Published;

        await bus.PublishAsync(new Announced(1), TestContext.Current.CancellationToken);

        before.ShouldBeEmpty();
        bus.Published.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Publishing_in_parallel_loses_nothing()
    {
        const int publishes = 500;
        FakeEventBus bus = new();

        await Parallel.ForAsync(0, publishes, TestContext.Current.CancellationToken, async (number, cancellationToken) =>
            await bus.PublishAsync(new Announced(number), cancellationToken));

        bus.Published.Count.ShouldBe(publishes);
    }
}
