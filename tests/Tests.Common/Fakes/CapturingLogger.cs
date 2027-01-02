using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Tests.Common.Fakes;

/// <summary>
/// Keeps everything logged through it, for the cases where the log is the behaviour: work that fails closed
/// changes nothing either way, so only its log line tells a diagnosable failure from a silent one.
/// </summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly Lock gate = new();
    private readonly List<LoggedEntry> entries = [];

    /// <summary>What was logged up to now. Later entries do not appear in a list already taken.</summary>
    public IReadOnlyList<LoggedEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return [.. entries];
            }
        }
    }

    /// <summary>The entries of one <c>[LoggerMessage]</c> method, whose name the generator uses as the event's.</summary>
    public IReadOnlyList<LoggedEntry> Named(string name) =>
        [.. Entries.Where(entry => entry.EventId.Name == name)];

    IDisposable? ILogger.BeginScope<TState>(TState state) => null;

    // The generated log methods ask first: answering false would make every "was not logged" assertion pass.
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Ensure.That(formatter).IsNotNull();
        LoggedEntry entry = new(logLevel, eventId, formatter(state, exception), FieldsOf(state), exception);

        lock (gate)
        {
            entries.Add(entry);
        }
    }

    private static Dictionary<string, object?> FieldsOf<TState>(TState state)
    {
        Dictionary<string, object?> fields = [with(StringComparer.Ordinal)];
        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var (name, value) in pairs.Where(pair => pair.Key != "{OriginalFormat}"))
            {
                fields[name] = value;
            }
        }

        return fields;
    }
}
