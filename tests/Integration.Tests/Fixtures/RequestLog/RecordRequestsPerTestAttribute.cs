using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit.v3;

[assembly: SmartSentinelEye.Integration.Tests.Fixtures.RequestLog.RecordRequestsPerTest]

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class RecordRequestsPerTestAttribute : BeforeAfterTestAttribute
{
    private static readonly JsonSerializerOptions Written = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => Begin(methodUnderTest);

    public override void After(MethodInfo methodUnderTest, IXunitTest test) => End();

    internal static void Begin(MethodInfo method) => RequestLogScope.Begin(method);

    internal static void End()
    {
        var scope = RequestLogScope.Current;
        if (scope is null)
        {
            return;
        }

        RequestLogScope.End(scope);

        var requests = scope.Requests;
        var sink = SinkOf(scope, requests);
        if (sink is null)
        {
            return;
        }

        RequestLogRoles roles = new();
        List<string> lines = [.. requests.Select(entry => Line(scope, roles, entry.Request, entry.Handler))];
        lines.Add(EndLine(scope));
        sink.Append(lines);
    }

    private static RequestLogSink? SinkOf(
        RequestLogScope scope,
        IReadOnlyList<(RecordedRequest Request, RequestRecordingHandler Handler)> requests)
    {
        if (scope.IsTest && RequestLogSink.FromEnvironment() is { } environment)
        {
            return environment;
        }

        return requests.Count > 0 ? requests[0].Handler.Sink : null;
    }

    private static string Line(
        RequestLogScope scope,
        RequestLogRoles roles,
        RecordedRequest request,
        RequestRecordingHandler handler)
    {
        JsonObject line = [];
        line["contentType"] = request.ContentType;
        line["headers"] = Headers(roles, request);
        line["invocation"] = scope.Invocation;
        line["method"] = request.Method;
        line["path"] = roles.Apply(request.Uri.AbsolutePath);
        line["query"] = roles.Query(request.Uri.Query.TrimStart('?'));
        line["seq"] = request.Sequence;
        line["target"] = RequestLogTargets.Resolve(handler.Model, request.Uri);
        line["test"] = scope.Test;
        if (Body(roles, request) is { } body)
        {
            line["body"] = body;
        }

        return Sorted(line).ToJsonString(Written);
    }

    private static JsonObject Headers(
        RequestLogRoles roles,
        RecordedRequest request)
    {
        JsonObject headers = [];
        foreach (var (name, value) in request.Headers)
        {
            headers[name] = name switch
            {
                "authorization" => roles.Authorization(value),
                "idempotency-key" => roles.IdempotencyKey(value),
                _ => roles.Apply(value),
            };
        }

        return headers;
    }

    private static JsonNode? Body(
        RequestLogRoles roles,
        RecordedRequest request)
    {
        if (request.BodyBytes is { } bytes && IsJson(request))
        {
            try
            {
                return roles.Apply(JsonNode.Parse(bytes));
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                // Not JSON, or JSON whose text cannot be unescaped: recorded as its type and length below.
            }
        }

        return request.BodyType is null && request.BodyBytes is null
            ? null
            : new JsonObject { ["length"] = request.BodyLength, ["type"] = request.BodyType ?? "JsonContent" };
    }

    private static bool IsJson(RecordedRequest request) =>
        request.BodyType is null || request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;

    private static string EndLine(RequestLogScope scope)
    {
        JsonObject line = new()
        {
            ["end"] = true,
            ["invocation"] = scope.Invocation,
            ["test"] = scope.Test,
            ["unscoped"] = RequestLogScope.TakeUnscoped(),
        };

        return line.ToJsonString(Written);
    }

    private static JsonObject Sorted(JsonObject line)
    {
        JsonObject sorted = [];
        foreach (var name in line.Select(property => property.Key).Order(StringComparer.Ordinal).ToList())
        {
            sorted[name] = line[name]?.DeepClone();
        }

        return sorted;
    }
}
