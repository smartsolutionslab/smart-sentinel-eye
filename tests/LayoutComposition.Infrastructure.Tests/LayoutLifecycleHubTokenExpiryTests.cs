using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

public class LayoutLifecycleHubTokenExpiryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_console_connection_is_closed_when_its_token_expires()
    {
        ManualTimeProvider time = new(Now);
        using var connection = await ConnectAsync(time, "management-web", Now.AddMinutes(5));

        time.Advance(TimeSpan.FromMinutes(4));
        connection.Aborted.ShouldBeFalse("the token is still valid");

        time.Advance(TimeSpan.FromMinutes(1));
        connection.Aborted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_kiosk_connection_is_closed_when_its_token_expires()
    {
        ManualTimeProvider time = new(Now);
        using var connection = await ConnectAsync(time, "kiosk-web", Now.AddMinutes(5));

        time.Advance(TimeSpan.FromMinutes(5));

        connection.Aborted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_wall_display_connection_outlives_its_token()
    {
        ManualTimeProvider time = new(Now);
        using var connection = await ConnectAsync(time, "kiosk-wall", Now.AddMinutes(5));

        time.Advance(TimeSpan.FromDays(1));

        connection.Aborted.ShouldBeFalse("a wall keeps its live values through an identity-provider outage");
        time.PendingTimerCount.ShouldBe(0);
    }

    [Fact]
    public async Task A_connection_that_ends_first_leaves_no_timer_behind()
    {
        ManualTimeProvider time = new(Now);
        using var connection = await ConnectAsync(time, "management-web", Now.AddHours(1));

        connection.Disconnect();

        time.PendingTimerCount.ShouldBe(0);
    }

    [Fact]
    public async Task A_token_with_no_expiry_schedules_nothing()
    {
        ManualTimeProvider time = new(Now);
        using var connection = await ConnectAsync(time, "management-web", expiry: null);

        time.Advance(TimeSpan.FromDays(1));

        connection.Aborted.ShouldBeFalse();
        time.PendingTimerCount.ShouldBe(0);
    }

    private static async Task<FakeConnection> ConnectAsync(
        TimeProvider time,
        string client,
        DateTimeOffset? expiry)
    {
        List<Claim> claims = [new("azp", client)];
        if (expiry is { } at)
        {
            claims.Add(new Claim("exp", at.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        FakeConnection connection = new(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
        using var hub = new LayoutLifecycleHub(time) { Context = connection, Groups = new NoGroups() };
        await hub.OnConnectedAsync();

        return connection;
    }

    private sealed class FakeConnection(ClaimsPrincipal user) : HubCallerContext, IDisposable
    {
        private readonly CancellationTokenSource aborted = new();

        public bool Aborted { get; private set; }

        public override string ConnectionId => "connection";

        public override string? UserIdentifier => null;

        public override ClaimsPrincipal? User => user;

        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

        public override IFeatureCollection Features { get; } = new FeatureCollection();

        public override CancellationToken ConnectionAborted => aborted.Token;

        public override void Abort()
        {
            Aborted = true;
            aborted.Cancel();
        }

        public void Disconnect() => aborted.Cancel();

        public void Dispose() => aborted.Dispose();
    }

    private sealed class NoGroups : IGroupManager
    {
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private readonly List<ScheduledTimer> timers = [];
        private DateTimeOffset now = start;

        public int PendingTimerCount => timers.Count(timer => !timer.Disposed && !timer.Fired);

        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ScheduledTimer timer = new(callback, state) { DueAt = now + dueTime };
            timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            now += delta;
            foreach (var due in timers.Where(timer => !timer.Disposed && !timer.Fired && timer.DueAt <= now).ToArray())
            {
                due.Fired = true;
                due.Fire();
            }
        }

        private sealed class ScheduledTimer(TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset DueAt { get; init; }

            public bool Disposed { get; private set; }

            public bool Fired { get; set; }

            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => Disposed = true;

            public ValueTask DisposeAsync()
            {
                Disposed = true;
                return ValueTask.CompletedTask;
            }
        }
    }
}
