using System.IO;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Http.Resilience;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

/// <summary>
/// A fixture client over a counting fake server, with the scope attribute driven by hand, so the recorder is observed
/// through the file the sink writes and nothing else.
/// </summary>
internal sealed class RequestLogRig : IDisposable
{
    private const string ClientName = "request-log-probe";

    private readonly string directory = Path.Combine(Path.GetTempPath(), $"request-log-{Guid.NewGuid():N}");
    private readonly MethodInfo scopedMethod = typeof(RequestLogRig).GetMethod(nameof(ScopedMethod))!;
    private readonly RecordRequestsPerTestAttribute attribute = new();

    internal RequestLogRig(
        HttpStatusCode status = HttpStatusCode.OK,
        bool installRecorder = true)
    {
        Sink = new RequestLogSink(Path.Combine(directory, "request-log", "shard-1.jsonl"));
        Server = new CountingServer(status);

        ServiceCollection services = new();
        var builder = services
            .AddHttpClient(ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => Server);

        FixtureHttpClients.Configure(builder, installRecorder ? Sink : null);

        // Zeroed so a retried case does not spend the real 2/4/8 s backoff.
        services.Configure<HttpStandardResilienceOptions>(
            $"{builder.Name}-standard",
            options =>
            {
                options.Retry.Delay = TimeSpan.Zero;
                options.Retry.UseJitter = false;
            });

        Client = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
    }

    internal RequestLogSink Sink { get; }

    internal CountingServer Server { get; }

    internal HttpClient Client { get; }

    /// <summary>The recorder on its own, with no resilience handler between it and the server.</summary>
    internal (HttpMessageInvoker Invoker, CountingServer Server) Bare()
    {
        CountingServer server = new(HttpStatusCode.OK);

        return (new HttpMessageInvoker(new RequestRecordingHandler(Sink) { InnerHandler = server }), server);
    }

    public static void ScopedMethod()
    {
        // Only its MethodInfo is used, as the runner would pass the test's.
    }

    internal void Begin() => attribute.Before(scopedMethod);

    internal void End() => attribute.After(scopedMethod);

    internal async Task<IReadOnlyList<JsonObject>> RecordAsync(Func<HttpClient, Task> test)
    {
        Begin();
        try
        {
            await test(Client);
        }
        finally
        {
            End();
        }

        return RequestLines();
    }

    internal static JsonObject Only(IReadOnlyList<JsonObject> lines)
    {
        lines.Count.ShouldBe(1);

        return lines[0];
    }

    internal string RawLog() => File.Exists(Sink.Path) ? File.ReadAllText(Sink.Path) : string.Empty;

    internal IReadOnlyList<JsonObject> RequestLines() =>
        [.. RawLog()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!.AsObject())
            .Where(line => line.ContainsKey("method"))];

    internal static async Task PostJsonAsync(
        HttpClient client,
        string path,
        string json,
        Action<HttpRequestHeaders>? headers = null)
    {
        using HttpRequestMessage message = new(HttpMethod.Post, $"https://x.test{path}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        headers?.Invoke(message.Headers);

        using var response = await client.SendAsync(message);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal sealed class CountingServer(HttpStatusCode status) : HttpMessageHandler
    {
        public int Attempts { get; private set; }

        public string? SeenContentType { get; private set; }

        public long? SeenContentLength { get; private set; }

        public string? SeenBody { get; private set; }

        public IReadOnlyDictionary<string, string> SeenHeaders { get; private set; } = new Dictionary<string, string>();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Attempts++;
            SeenHeaders = request.Headers.NonValidated.ToDictionary(
                header => header.Key.ToLowerInvariant(),
                header => header.Value.ToString(),
                StringComparer.Ordinal);

            if (request.Content is not null)
            {
                SeenContentType = request.Content.GetType().Name;
                SeenContentLength = request.Content.Headers.ContentLength;
                SeenBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(status);
        }
    }
}
