using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Tests.Common.Fakes;

/// <summary>A clock that stands still until a test moves it.</summary>
public sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = utcNow;

    public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
}
