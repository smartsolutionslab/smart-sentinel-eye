using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.ServiceDefaults.Tests;

public class ResilienceLogLevelTests
{
    [Fact]
    public async Task A_healthy_call_writes_one_attempt_record_and_no_pipeline_summary_at_information()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        RecordingProvider recorder = new();
        builder.Logging.ClearProviders().AddProvider(recorder);
        builder.Services.AddHttpClient("probe").ConfigurePrimaryHttpMessageHandler(() => new HealthyHandler());
        using var host = builder.Build();

        using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("probe");
        using var response = await client.GetAsync(new Uri("http://probe.test/ping"), CancellationToken.None);

        recorder.InformationFromPolly.ShouldBe(["ExecutionAttempt"]);
    }

    private sealed class HealthyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class RecordingProvider : ILoggerProvider
    {
        public List<string?> InformationFromPolly { get; } = [];

        public ILogger CreateLogger(string categoryName) =>
            new RecordingLogger(categoryName == "Polly" ? InformationFromPolly : []);

        public void Dispose()
        {
        }
    }

    private sealed class RecordingLogger(List<string?> events) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Information)
            {
                events.Add(eventId.Name);
            }
        }
    }
}
