using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// Why layout-composition runs once (ADR-0153). Two instances share one queue, and each tells only its own screens.
/// When a change makes both tell all screens, this test fails and becomes the proof that a second instance is allowed.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class TwoLayoutCompositionInstancesIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string Service = "layout-composition";
    private const int Publications = 8;
    private static readonly TimeSpan JoinDeadline = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FrameDeadline = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SettleWindow = TimeSpan.FromSeconds(2);

    public async ValueTask InitializeAsync() => await aspire.ResetLayoutCompositionAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task With_two_instances_a_published_layout_reaches_the_screens_of_only_one()
    {
        await using var second = await SecondInstance.StartAsync(aspire, Service);
        using var admin = await aspire.CreateAdminClientAsync(Service);
        var camera = await LayoutRequests.RegisterCameraAsync(aspire);
        await using var screenOfFirst = await Screen.ConnectAsync(aspire, aspire.HubUri(Service, LayoutLifecycleHub.Path));
        await using var screenOfSecond = await Screen.ConnectAsync(aspire, new Uri(second.Address, LayoutLifecycleHub.Path));
        await PublishUntilBothHeardOneAsync(admin, camera, screenOfFirst, screenOfSecond);

        List<Guid> published = [];
        for (var publication = 0; publication < Publications; publication++)
        {
            published.Add(await PublishLayoutAsync(admin, camera));
        }

        using CancellationTokenSource deadline = new(FrameDeadline);
        while (published.Any(layout => !screenOfFirst.Heard(layout) && !screenOfSecond.Heard(layout)))
        {
            await Task.Delay(50, deadline.Token);
        }

        await Task.Delay(SettleWindow);
        published
            .Where(layout => screenOfFirst.Heard(layout) && screenOfSecond.Heard(layout))
            .ShouldBeEmpty("a layout reached the screens of both instances, which ADR-0153 says cannot happen yet");
    }

    private static async Task PublishUntilBothHeardOneAsync(HttpClient admin, Guid camera, Screen first, Screen second)
    {
        using CancellationTokenSource deadline = new(JoinDeadline);
        while (first.Silent || second.Silent)
        {
            await PublishLayoutAsync(admin, camera);
            await Task.Delay(500, deadline.Token);
        }
    }

    private static async Task<Guid> PublishLayoutAsync(HttpClient admin, Guid camera)
    {
        var created = await admin.PostAsJsonAsync(
            "/layouts",
            new CreateLayoutBodyBuilder()
                .WithName($"Two-{Guid.NewGuid():N}"[..16])
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
                .Build());
        created.EnsureSuccessStatusCode();
        var layout = await created.Content.ReadFromJsonAsync<Guid>();
        (await LayoutRequests.PostAsync(admin, layout, "revisions/1/publish")).EnsureSuccessStatusCode();

        return layout;
    }

    private sealed class Screen(HubConnection hub) : IAsyncDisposable
    {
        private readonly ConcurrentDictionary<Guid, bool> layouts = new();

        public bool Silent => layouts.IsEmpty;

        public bool Heard(Guid layout) => layouts.ContainsKey(layout);

        public static async Task<Screen> ConnectAsync(AspireFixture aspire, Uri address)
        {
            var token = await aspire.GetAdminAccessTokenAsync();
            Screen screen = new(new HubConnectionBuilder()
                .WithUrl(address, options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
                .Build());
            await screen.StartAsync();

            return screen;
        }

        public ValueTask DisposeAsync() => hub.DisposeAsync();

        private Task StartAsync()
        {
            hub.On<JsonElement>(
                "LayoutRevisionPublished",
                payload => layouts.TryAdd(payload.GetProperty("layout").GetGuid(), true));

            return hub.StartAsync();
        }
    }
}
