using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

/// <summary>
/// A <see cref="RecordingLogger"/> for a constructor that asks for
/// <see cref="ILogger{TCategoryName}"/>.
/// </summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly RecordingLogger inner = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries => inner.Entries;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        inner.Log(logLevel, eventId, state, exception, formatter);
}
