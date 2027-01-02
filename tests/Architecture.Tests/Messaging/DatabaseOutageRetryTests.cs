using System.Net.Sockets;
using Npgsql;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Contracts.Identity;
using SmartSentinelEye.Shared.Contracts.OverlayDesigner;
using Wolverine;

namespace SmartSentinelEye.Architecture.Tests.Messaging;

/// <summary>A message that arrives while the database is briefly away is still carried out.</summary>
public sealed class DatabaseOutageRetryTests
{
    private const int Retries = 5;

    [Theory]
    [InlineData("stream-distribution", typeof(CameraRegisteredV1))]
    [InlineData("stream-distribution", typeof(CameraAddressChangedV1))]
    [InlineData("stream-distribution", typeof(CameraRetiredV1))]
    [InlineData("event-ingestion", typeof(WebhookIntegrationRotatedV1))]
    [InlineData("identity", typeof(WebhookIntegrationRevokedV1))]
    [InlineData("identity", typeof(WebhookClientRaceDisableFailed))]
    [InlineData("layout-composition", typeof(OverlayRevisionPublishedV3))]
    [InlineData("layout-composition", typeof(OverlayRevisionArchivedV1))]
    public async Task A_message_lost_to_an_outage_is_tried_again_before_it_is_dead_lettered(string service, Type messageType)
    {
        await using var composition = await DurableOutboxComposition.StartAsync(service);
        NpgsqlException outage = new("refused", new SocketException());

        var rule = composition.FailuresOf(messageType).Where(rule => rule.Match.Matches(outage)).ShouldHaveSingleItem();

        Enumerable.Range(1, Retries)
            .Select(attempt => rule.TryCreateContinuation(outage, new Envelope { Attempts = attempt }, out var next)
                ? next?.GetType().Name
                : "none")
            .ShouldAllBe(name => name == "RetryInlineContinuation");
    }
}
