namespace SmartSentinelEye.ScenarioSimulator.Scenario;

/// <summary>
/// The fab every scenario plays in. Named on each request, because the simulator's account holds every fab and
/// the services do not guess which one a write is for (ADR-0114).
/// </summary>
internal static class ScenarioFab
{
    internal const string Name = "munich";
}
