using Microsoft.AspNetCore.SignalR.Client;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Integration.Tests.Identity;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>Asks a real token, because the hub reads the expiry from a claim the unit tests make up.</summary>
[Collection(AspireCollection.Name)]
public sealed class HubClosesAtTokenExpiryIntegrationTests(AspireFixture aspire)
{
    private const int TokenLifetimeSeconds = 20;

    private readonly RealmProbe realm = new(aspire);

    [Fact]
    public async Task A_connection_is_open_while_its_token_lives_and_closed_once_it_has_expired()
    {
        var clientId = $"hub-expiry-probe-{Guid.CreateVersion7():N}";
        await realm.PlantPasswordGrantClientAsync(
            clientId,
            ["sse-identity", "sse-audience", "sse-groups", "sse.layouts.read"],
            CancellationToken.None,
            new Dictionary<string, string> { ["access.token.lifespan"] = $"{TokenLifetimeSeconds}" });

        try
        {
            var requestedAt = DateTimeOffset.UtcNow;
            var token = await aspire.GetAccessTokenForClientAsync(
                clientId, "operator", SeededCredentials.Operator, "openid");

            TaskCompletionSource<DateTimeOffset> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var connection = new HubConnectionBuilder()
                .WithUrl(
                    aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                    options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
                .Build();
            connection.Closed += _ =>
            {
                closed.TrySetResult(DateTimeOffset.UtcNow);
                return Task.CompletedTask;
            };

            await connection.StartAsync();

            var closedAt = await closed.Task.WaitAsync(TimeSpan.FromSeconds(TokenLifetimeSeconds + 15));

            // Two seconds of slack: `exp` is whole seconds, and the two clocks are not the same one.
            (closedAt - requestedAt).ShouldBeGreaterThan(TimeSpan.FromSeconds(TokenLifetimeSeconds - 2));
        }
        finally
        {
            await realm.DeleteAsync(clientId, CancellationToken.None);
        }
    }
}
