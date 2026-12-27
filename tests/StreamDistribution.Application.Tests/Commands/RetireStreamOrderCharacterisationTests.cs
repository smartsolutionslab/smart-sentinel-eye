using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;
using SmartSentinelEye.StreamDistribution.Application.Tests.Fakes;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Domain.Tests.Stream.Builders;

namespace SmartSentinelEye.StreamDistribution.Application.Tests.Commands;

/// <summary>
/// Characterisation: a retire commits the row before it asks the gateway to remove the path, so a retire that
/// meets an outage still leaves the row terminal and the sweep has nothing to re-add.
/// </summary>
public class RetireStreamOrderCharacterisationTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-17T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_retire_commits_the_row_before_it_asks_the_gateway_to_remove_the_path()
    {
        var camera = CameraIdentifier.From(Guid.CreateVersion7());
        InMemoryStreamRepository streams = new();
        streams.Add(new StreamBuilder().ForCamera(camera).Build());
        await streams.SaveAsync(CancellationToken.None);

        var savesBeforeRetire = streams.SaveCallCount;
        List<StreamState> statesAsCommitted = [];
        streams.OnSave = () => statesAsCommitted.Add(streams.Streams.Single().State);
        var savesWhenRemovalWasAttempted = -1;
        FakeRtspGateway gateway = new()
        {
            OnRemovePath = _ =>
            {
                savesWhenRemovalWasAttempted = streams.SaveCallCount;
                throw new HttpRequestException("MediaMTX unreachable");
            },
        };
        RetireStreamCommandHandler handler = new(
            streams,
            gateway,
            new FixedClock(Moment),
            NullLogger<RetireStreamCommandHandler>.Instance);

        var result = await handler.HandleAsync(new RetireStreamCommand(
            camera,
            FabIdentifier.From("munich"),
            Option<string>.None,
            OperatorIdentifier.From(Guid.CreateVersion7())), CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        savesWhenRemovalWasAttempted.ShouldBe(savesBeforeRetire + 1);
        streams.SaveCallCount.ShouldBe(savesBeforeRetire + 1);
        statesAsCommitted.ShouldBe([StreamState.Retired]);
        streams.Streams.ShouldHaveSingleItem().State.ShouldBe(StreamState.Retired);
    }
}
