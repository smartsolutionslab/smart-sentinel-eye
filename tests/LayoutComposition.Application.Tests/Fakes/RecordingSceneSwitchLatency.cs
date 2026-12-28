using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;

public sealed class RecordingSceneSwitchLatency(FakeLayoutLifecycleBroadcaster broadcaster) : ISceneSwitchLatency
{
    public List<(DateTimeOffset? RootIngestedAt, int PushesBefore)> Recorded { get; } = [];

    public void RecordEventToSceneSwitch(DateTimeOffset? rootIngestedAt) =>
        Recorded.Add((rootIngestedAt, broadcaster.WallSceneChanged.Count));
}
