using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

/// <summary>Records level, rendered message and exception of everything logged.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly List<(LogLevel Level, string Message, Exception? Exception)> entries = [];

    public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
    {
        get
        {
            lock (entries)
            {
                return [.. entries];
            }
        }
    }

    public IDisposable BeginScope<TState>(TState state)
        where TState : notnull => CapturingLoggerScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        lock (entries)
        {
            entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}

internal sealed class CapturingLoggerScope : IDisposable
{
    public static CapturingLoggerScope Instance { get; } = new();

    public void Dispose()
    {
    }
}
