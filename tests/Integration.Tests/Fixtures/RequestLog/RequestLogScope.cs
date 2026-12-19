using System.Collections.Concurrent;
using System.Reflection;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

/// <summary>The requests one test sent, held in memory until the test ends.</summary>
internal sealed class RequestLogScope
{
    private static readonly AsyncLocal<RequestLogScope?> Held = new();
    private static readonly ConcurrentDictionary<string, int> Invocations = new(StringComparer.Ordinal);
    private static int unscoped;

    private readonly ConcurrentQueue<(RecordedRequest Request, RequestRecordingHandler Handler)> requests = [];
    private int sequence;

    private RequestLogScope(
        string test,
        int invocation,
        RequestLogScope? previous)
    {
        Test = test;
        Invocation = invocation;
        Previous = previous;
    }

    internal static RequestLogScope? Current => Held.Value;

    internal string Test { get; }

    internal int Invocation { get; }

    internal RequestLogScope? Previous { get; }

    internal IReadOnlyList<(RecordedRequest Request, RequestRecordingHandler Handler)> Requests =>
        [.. requests.OrderBy(entry => entry.Request.Sequence)];

    internal static RequestLogScope Begin(MethodInfo method)
    {
        var type = method.ReflectedType ?? method.DeclaringType;
        var test = type is null ? method.Name : $"{type.FullName}.{method.Name}";
        var invocation = Invocations.AddOrUpdate(test, 1, (_, count) => count + 1);
        RequestLogScope scope = new(test, invocation, Held.Value);
        Held.Value = scope;

        return scope;
    }

    internal static void CountUnscoped() => Interlocked.Increment(ref unscoped);

    internal static int TakeUnscoped() => Interlocked.Exchange(ref unscoped, 0);

    internal static void End(RequestLogScope scope) => Held.Value = scope.Previous;

    internal void Add(
        RecordedRequest request,
        RequestRecordingHandler handler) =>
        requests.Enqueue((request with { Sequence = Interlocked.Increment(ref sequence) }, handler));
}
