using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class IngestHealthCheckTests
{
    private static readonly TimeSpan Tolerated = IngestHealthCheck.ToleratedStandstill;
    private static readonly TimeSpan TooLong = Tolerated + TimeSpan.FromSeconds(1);

    private readonly ManualTimeProvider time = new(DateTimeOffset.UnixEpoch);
    private readonly IngestProgress progress;

    public IngestHealthCheckTests() => progress = new IngestProgress(time);

    [Fact]
    public async Task A_service_that_never_starts_listening_is_degraded_after_the_tolerated_time()
    {
        time.Advance(Tolerated);
        (await StatusAsync()).ShouldBe(HealthStatus.Healthy);

        time.Advance(TimeSpan.FromSeconds(1));
        (await StatusAsync()).ShouldBe(HealthStatus.Degraded);
    }

    [Fact]
    public async Task A_lost_connection_is_degraded_until_the_service_listens_again()
    {
        progress.ListeningChanged(true);
        time.Advance(TooLong);
        (await StatusAsync()).ShouldBe(HealthStatus.Healthy);

        progress.ListeningChanged(false);
        time.Advance(TooLong);
        (await StatusAsync()).ShouldBe(HealthStatus.Degraded);

        progress.ListeningChanged(true);
        (await StatusAsync()).ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Events_that_wait_without_any_being_stored_are_degraded()
    {
        progress.ListeningChanged(true);
        progress.EventsWaiting();
        time.Advance(Tolerated);
        progress.EventsWaiting();
        time.Advance(TimeSpan.FromSeconds(1));

        (await StatusAsync()).ShouldBe(HealthStatus.Degraded);
    }

    [Fact]
    public async Task A_long_backlog_that_keeps_moving_is_healthy()
    {
        progress.ListeningChanged(true);
        progress.EventsWaiting();
        for (var stored = 0; stored < 5; stored++)
        {
            time.Advance(Tolerated);
            progress.EventReleased();
        }

        (await StatusAsync()).ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Nothing_waiting_is_healthy_however_long_it_lasts()
    {
        progress.ListeningChanged(true);
        progress.EventsWaiting();
        progress.NothingWaiting();
        time.Advance(TimeSpan.FromDays(1));

        (await StatusAsync()).ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public async Task The_report_names_no_dependency()
    {
        progress.EventsWaiting();
        time.Advance(TooLong);

        var description = (await CheckAsync()).Description.ShouldNotBeNull();

        foreach (var dependency in new[] { "mqtt", "mosquitto", "broker", "postgres", "database", "keycloak" })
        {
            description.ShouldNotContain(dependency, Case.Insensitive);
        }
    }

    [Fact]
    public void The_module_registers_the_check_as_degraded_at_worst()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:event-ingestion-db"] = "Host=localhost;Database=x;Username=u;Password=p",
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:messaging"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:keycloak"] = "http://localhost:8080",
            ["Mosquitto:Endpoint"] = "localhost:1883",
        });
        builder.AddEventIngestionInfrastructure();
        using var host = builder.Build();

        var registration = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Where(candidate => candidate.Name == "ingest")
            .ShouldHaveSingleItem();

        registration.FailureStatus.ShouldBe(HealthStatus.Degraded);
        registration.Factory(host.Services).ShouldBeOfType<IngestHealthCheck>();
    }

    private async Task<HealthStatus> StatusAsync() => (await CheckAsync()).Status;

    private Task<HealthCheckResult> CheckAsync() =>
        new IngestHealthCheck(progress).CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
}
