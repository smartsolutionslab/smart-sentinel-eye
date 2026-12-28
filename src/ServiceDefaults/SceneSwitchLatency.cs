using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>Records rule-driven scene switches into <see cref="LatencyBudget"/>'s meter, as a series of their own.</summary>
public sealed class SceneSwitchLatency(IClock clock) : ISceneSwitchLatency
{
    public void RecordEventToSceneSwitch(DateTimeOffset? rootIngestedAt)
    {
        if (rootIngestedAt is { } accepted)
        {
            LatencyBudget.RecordSceneSwitch(clock.UtcNow - accepted);
        }
    }
}
