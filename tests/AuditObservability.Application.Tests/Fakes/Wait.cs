using System.Runtime.CompilerServices;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

internal static class Wait
{
    // A failure bound, not a duration: a condition that holds is seen within milliseconds.
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Waits until <paramref name="condition"/> holds and fails the test if it never does, so an assertion that
    /// something did not happen cannot pass because the worker never got that far.
    /// </summary>
    public static async Task UntilAsync(
        Func<bool> condition,
        [CallerArgumentExpression(nameof(condition))] string description = "")
    {
        var limit = DateTime.UtcNow + Deadline;
        while (!condition())
        {
            (DateTime.UtcNow < limit).ShouldBeTrue($"not reached within {Deadline.TotalSeconds:0} seconds: {description}");
            await Task.Delay(10);
        }
    }
}
