namespace SmartSentinelEye.Shared.CQRS;

/// <summary>
/// Records how long a rule-driven scene switch took, from the plant-floor event being accepted to the push to the wall.
/// Apart from <see cref="ILatencyBudget"/> because a scene switch is not a leg of the latency budget (ADR-0157).
/// </summary>
public interface ISceneSwitchLatency
{
    /// <summary>Call after the push. A <see langword="null"/> start means no event caused the switch: nothing is recorded.</summary>
    void RecordEventToSceneSwitch(DateTimeOffset? rootIngestedAt);
}
