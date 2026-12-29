namespace SmartSentinelEye.ScenarioSimulator.CameraCatalog;

/// <summary>A catalogued camera that plays from the simulator. Its version changes with its address.</summary>
public sealed record SimulatedCamera(Guid Camera, int Version, string Fab, string Name);
