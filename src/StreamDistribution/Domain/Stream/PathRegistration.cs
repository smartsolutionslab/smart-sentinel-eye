namespace SmartSentinelEye.StreamDistribution.Domain.Stream;

/// <summary>
/// What an add did, so a caller removes only a path its own add created. An enum
/// rather than a string value object (constitution §II): it is a closed pair of
/// outcomes, not a value that is stored or shown.
/// </summary>
public enum PathRegistration { Created, AlreadyRegistered }
