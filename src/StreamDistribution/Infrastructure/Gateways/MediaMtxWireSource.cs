namespace SmartSentinelEye.StreamDistribution.Infrastructure.Gateways;

internal static class MediaMtxWireSource
{
    private const string SchemeSeparator = "://";

    // MediaMTX refuses an upper-case scheme; credentials, host and path are case-sensitive and stay as stored.
    public static string From(string source)
    {
        var end = source.IndexOf(SchemeSeparator, StringComparison.Ordinal);

        return end < 0
            ? source
            : string.Concat(source[..end].ToLowerInvariant(), source.AsSpan(end));
    }
}
