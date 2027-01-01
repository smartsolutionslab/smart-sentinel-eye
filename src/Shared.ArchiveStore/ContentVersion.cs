namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>
/// What the store holds at one moment. Content restored without its attributes exists but has no ETag, and can
/// then be replaced without a check.
/// </summary>
public readonly record struct ContentVersion(bool Exists, string? ETag);
