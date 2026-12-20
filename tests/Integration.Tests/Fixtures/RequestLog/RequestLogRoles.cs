using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

/// <summary>
/// Rewrites run-random values into numbered roles, so the structure of a request survives and no secret is written.
/// One instance per test: each role numbers its values in order of first appearance.
/// </summary>
internal sealed partial class RequestLogRoles
{
    private static readonly HashSet<string> SecretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "secret",
        "clientSecret",
        "client_secret",
        "token",
    };

    private readonly Dictionary<string, Dictionary<string, int>> numbers = new(StringComparer.Ordinal);

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*")]
    private static partial Regex JsonWebToken();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?")]
    private static partial Regex Instant();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?$")]
    private static partial Regex WholeInstant();

    // The dashed form comes first, so an all-zero identifier is kept whole instead of being read as a hex run.
    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|[0-9a-fA-F]{8,}")]
    private static partial Regex HexRun();

    [GeneratedRegex(@"rtsp://10\.0\.5\.(\d+)/h264")]
    private static partial Regex CameraAddress();

    internal string Authorization(string value)
    {
        Ensure.That(value).IsNotNull();

        var space = value.IndexOf(' ', StringComparison.Ordinal);
        var scheme = space < 0 ? value : value[..space];
        var parameter = space < 0 ? string.Empty : value[(space + 1)..];

        if (scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) && Principal(parameter) is { } principal)
        {
            return $"jwt:{principal}";
        }

        if (scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase) && BasicUser(parameter) is { } user)
        {
            return $"basic:{user}";
        }

        return Role("secret", value);
    }

    internal string IdempotencyKey(string value) => Role("key", value);

    internal string Query(string query)
    {
        Ensure.That(query).IsNotNull();

        return string.Join('&', query.Split('&').Select(QueryParameter));
    }

    internal string Apply(string value)
    {
        Ensure.That(value).IsNotNull();

        var text = JsonWebToken().Replace(value, match => Role("jwt", match.Value, Principal(match.Value) ?? "unknown"));
        text = Instant().Replace(text, match => Role("instant", match.Value));
        text = HexRun().Replace(text, HexOrIdentifier);

        return CameraAddress().Replace(text, match => $"rtsp://10.0.5.{Role("octet", match.Groups[1].Value)}/h264");
    }

    internal JsonNode? Apply(JsonNode? node) => node switch
    {
        JsonObject properties => Rewrite(properties),
        JsonArray items => new JsonArray([.. items.Select(Apply)]),
        JsonValue scalar when scalar.TryGetValue<string>(out var text) => JsonValue.Create(Apply(text)),
        _ => node?.DeepClone(),
    };

    private string QueryParameter(string parameter)
    {
        var equals = parameter.IndexOf('=', StringComparison.Ordinal);
        if (equals < 0)
        {
            return Apply(parameter);
        }

        var name = parameter[..equals];
        var value = Uri.UnescapeDataString(parameter[(equals + 1)..]);

        if (name == "cursor")
        {
            return $"{name}={Role("cursor", value)}";
        }

        if (IsSecret(name, value))
        {
            return $"{name}={Role("secret", value)}";
        }

        return WholeInstant().IsMatch(value) ? $"{name}={Role("instant", value)}" : Apply(parameter);
    }

    private JsonObject Rewrite(JsonObject properties)
    {
        JsonObject rewritten = [];
        foreach (var (name, value) in properties)
        {
            rewritten[name] = value is JsonValue scalar && scalar.TryGetValue<string>(out var text) && IsSecret(name, text)
                ? JsonValue.Create(Role("secret", text))
                : Apply(value);
        }

        return rewritten;
    }

    private static bool IsSecret(
        string name,
        string value) =>
        SecretNames.Contains(name) && !(name.Equals("token", StringComparison.OrdinalIgnoreCase) && JsonWebToken().IsMatch(value));

    private string HexOrIdentifier(Match match)
    {
        var run = match.Value;
        if (run.Length is not (32 or 36))
        {
            return $"<hex{run.Length}#{Number("hex", run.ToLowerInvariant())}>";
        }

        var compact = run.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

        return compact.All(digit => digit == '0') ? run : Role("id", compact);
    }

    private string Role(
        string kind,
        string key,
        string? label = null)
    {
        var shown = label is null ? kind : $"{kind}:{label}";

        return $"<{shown}#{Number(kind, key)}>";
    }

    private int Number(
        string kind,
        string key)
    {
        if (!numbers.TryGetValue(kind, out var known))
        {
            known = new Dictionary<string, int>(StringComparer.Ordinal);
            numbers[kind] = known;
        }

        if (!known.TryGetValue(key, out var number))
        {
            number = known.Count + 1;
            known[key] = number;
        }

        return number;
    }

    private string? Principal(string token)
    {
        if (!JsonWebToken().IsMatch(token) || Base64Url(token.Split('.')[1]) is not { } payload)
        {
            return null;
        }

        try
        {
            var claims = JsonNode.Parse(payload)?.AsObject();
            var name = claims?["preferred_username"]?.GetValue<string>() ?? claims?["azp"]?.GetValue<string>();

            return name is null ? null : Apply(name);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private string? BasicUser(string credentials)
    {
        Span<byte> buffer = new byte[credentials.Length];
        if (!Convert.TryFromBase64String(credentials, buffer, out var written))
        {
            return null;
        }

        var decoded = Encoding.UTF8.GetString(buffer[..written]);
        var colon = decoded.IndexOf(':', StringComparison.Ordinal);

        return Apply(colon < 0 ? decoded : decoded[..colon]);
    }

    private static byte[]? Base64Url(string segment)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        Span<byte> buffer = new byte[padded.Length];

        return Convert.TryFromBase64String(padded, buffer, out var written) ? buffer[..written].ToArray() : null;
    }
}
