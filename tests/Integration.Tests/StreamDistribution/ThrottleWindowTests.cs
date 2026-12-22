using Xunit.Sdk;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

[Trait("Category", "FixtureLogic")]
public sealed class ThrottleWindowTests
{
    private const int PermitLimit = 50;

    [Fact]
    public async Task The_drive_reaches_a_refusal_wherever_one_window_boundary_falls_inside_it()
    {
        List<int> boundariesThatHidTheRefusal = [];

        for (var boundary = 0; boundary <= PermitLimit; boundary++)
        {
            var window = new FakeWindow(boundary);
            try
            {
                await ThrottleWindow.DriveUntilRefusedAsync(PermitLimit, window.SendAsync);
            }
            catch (FailException)
            {
                boundariesThatHidTheRefusal.Add(boundary);
            }
        }

        boundariesThatHidTheRefusal.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_drive_stops_at_the_first_refusal()
    {
        var window = new FakeWindow(boundaryAfter: 0);

        await ThrottleWindow.DriveUntilRefusedAsync(PermitLimit, window.SendAsync);

        window.Sent.ShouldBe(PermitLimit + 1);
    }

    [Fact]
    public async Task The_drive_fails_when_nothing_ever_refuses()
    {
        var exception = await Should.ThrowAsync<FailException>(
            () => ThrottleWindow.DriveUntilRefusedAsync(PermitLimit, () => Task.FromResult(HttpStatusCode.Unauthorized)));

        exception.Message.ShouldContain("the window never refused");
    }

    /// <summary>A fixed window whose permits are restored once, after <paramref name="boundaryAfter"/> requests.</summary>
    private sealed class FakeWindow(int boundaryAfter)
    {
        private int permits = PermitLimit;

        public int Sent { get; private set; }

        public Task<HttpStatusCode> SendAsync()
        {
            if (Sent == boundaryAfter)
            {
                permits = PermitLimit;
            }

            Sent++;
            return Task.FromResult(permits-- > 0 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests);
        }
    }
}
