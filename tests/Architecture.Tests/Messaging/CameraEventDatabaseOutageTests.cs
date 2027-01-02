using System.Net.Sockets;
using Npgsql;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using Wolverine;

namespace SmartSentinelEye.Architecture.Tests.Messaging;

/// <summary>A camera event that arrives while the database is briefly away still reaches the camera's stream.</summary>
public sealed class CameraEventDatabaseOutageTests
{
    private const int Retries = 5;

    [Theory]
    [InlineData(typeof(CameraRegisteredV1))]
    [InlineData(typeof(CameraAddressChangedV1))]
    [InlineData(typeof(CameraRetiredV1))]
    public async Task A_camera_event_lost_to_an_outage_is_tried_again_before_it_is_dead_lettered(Type messageType)
    {
        await using var streams = await DurableOutboxComposition.StartAsync("stream-distribution");
        NpgsqlException outage = new("refused", new SocketException());

        var rule = streams.FailuresOf(messageType).Where(rule => rule.Match.Matches(outage)).ShouldHaveSingleItem();

        Enumerable.Range(1, Retries)
            .Select(attempt => rule.TryCreateContinuation(outage, new Envelope { Attempts = attempt }, out var next)
                ? next?.GetType().Name
                : "none")
            .ShouldAllBe(name => name == "RetryInlineContinuation");
    }
}
