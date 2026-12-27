using System.Globalization;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>
/// NFR-001's own span, row by row: from the bus handing the event over to the row being written.
/// The commit itself falls just outside it.
/// </summary>
public readonly record struct RequirementSpan(
    double P50Ms,
    double P99Ms,
    double MaxMs,
    double WaitedP50Ms,
    double WaitedP99Ms,
    int RowsWithoutSpan)
{
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"""
         requirement span (receipt → written)  : p50 {P50Ms:F1} ms, p99 {P99Ms:F1} ms, max {MaxMs:F1} ms
           of it waiting for the handler       : p50 {WaitedP50Ms:F1} ms, p99 {WaitedP99Ms:F1} ms
           rows without a usable span          : {RowsWithoutSpan}
         """);
}
