namespace SmartSentinelEye.Shared.Kernel;

// .NET 11's parser refuses a bracketed host carrying a prefix length, unusual zone characters or trailing text. This
// rewrites such an address to the bare one, so the userinfo of an address the earlier parser read can still be read;
// what it would not have read is returned unchanged.
internal static class BracketedHostStandIn
{
    // 'rtsp://[fe80::1%25a!b/64]x/s' becomes 'rtsp://[fe80::1]/s'.
    public static string For(string url)
    {
        var authority = UrlAuthority.TextFromTheAuthority(url.AsSpan().TrimStart()).ToString();
        var start = authority.StartsWith('[') ? 0 : authority.IndexOf('@', StringComparison.Ordinal) + 1;
        var close = authority.IndexOf(']', start);

        if (start >= authority.Length || authority[start] != '[' || close < 0)
        {
            return url;
        }

        var content = authority.AsSpan(start + 1, close - start - 1);

        if (WasUnreadable(content, userInfoIsOver: start > 0))
        {
            return url;
        }

        var rest = PastTheJunk(authority[(close + 1)..], userInfoIsOver: start > 0 || content.ContainsAny(UrlAuthority.PathStarts));

        return string.Concat(url.AsSpan(0, url.Length - authority.Length), authority.AsSpan(0, start), $"[{BareAddress(content)}]", rest);
    }

    // An '@' ahead of any delimiter ended a userinfo, and outside a zone '?', '#' and '@' were unreadable.
    private static bool WasUnreadable(ReadOnlySpan<char> content, bool userInfoIsOver)
    {
        var at = content.IndexOf('@');
        var terminator = UrlAuthority.IndexOfTheTerminator(content);

        return (!userInfoIsOver && at >= 0 && (terminator < 0 || at < terminator))
            || (!content.Contains('%') && content.ContainsAny('?', '#', '@'));
    }

    // Ahead of a '/', the parser accepted a lone trailing ':' and a single hex group as the start of an address.
    private static string BareAddress(ReadOnlySpan<char> content)
    {
        var suffix = content.IndexOfAny('%', '/');
        var address = suffix < 0 ? content : content[..suffix];

        if (!content.Contains('/'))
        {
            return address.ToString();
        }

        if (UrlAuthority.EndsInALoneColon(address))
        {
            return address[..^1].ToString();
        }

        return address.Contains(':') ? address.ToString() : $"{address}::";
    }

    // Text glued on after ']' is dropped up to the path. A port, a '\' and an '@' with a host after it are left for
    // the parser to judge.
    private static string PastTheJunk(string rest, bool userInfoIsOver)
    {
        var end = rest.AsSpan().IndexOfAny(UrlAuthority.PathStarts);
        var junk = end < 0 ? rest : rest[..end];
        var at = junk.LastIndexOf('@');
        var startsUserinfo = !userInfoIsOver && at >= 0 && (!junk.AsSpan(at + 1).Trim().IsEmpty || (at == 0 && end >= 0));

        return rest.StartsWith(':') || rest.StartsWith('\\') || startsUserinfo ? rest : rest[junk.Length..];
    }
}
