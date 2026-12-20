namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal sealed record WireRules(
    IReadOnlyList<string> AbsentEqualsNull,
    IReadOnlyList<string> Verbatim)
{
    public static WireRules None { get; } = new([], []);
}
