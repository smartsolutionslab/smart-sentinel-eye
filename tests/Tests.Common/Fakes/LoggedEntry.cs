using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.Tests.Common.Fakes;

/// <summary>One log entry as a sink receives it, its structured fields included.</summary>
public sealed record LoggedEntry(
    LogLevel Level,
    EventId EventId,
    string Message,
    IReadOnlyDictionary<string, object?> Fields,
    Exception? Exception)
{
    /// <summary>One field as text, or <c>null</c> when the entry does not carry it.</summary>
    public string? Field(string name) =>
        Fields.TryGetValue(name, out var value) ? value?.ToString() : null;
}
