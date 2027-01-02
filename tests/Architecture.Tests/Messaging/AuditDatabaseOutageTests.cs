using System.Net.Sockets;
using Npgsql;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using Wolverine;

namespace SmartSentinelEye.Architecture.Tests.Messaging;

/// <summary>An audit row that could not be written because the database was briefly away is written later.</summary>
public sealed class AuditDatabaseOutageTests
{
    private const int Retries = 5;

    public static TheoryData<Type, Exception> Outages() => new()
    {
        { typeof(CameraRenamedV1), new NpgsqlException("refused", new SocketException()) },
        { typeof(CameraAddressReadV1), Postgres(PostgresErrorCodes.AdminShutdown) },
        { typeof(FabEventIngestedV1), Postgres(PostgresErrorCodes.CannotConnectNow) },
        {
            typeof(CameraRenamedV1),
            new InvalidOperationException("likely due to a transient failure", Postgres(PostgresErrorCodes.TooManyConnections))
        },
        { typeof(CameraRenamedV1), new ObjectDisposedException(nameof(NpgsqlTransaction)) },
    };

    public static TheoryData<Exception> OtherFailures() =>
    [
        new InvalidOperationException("unmapped event"),
        new ObjectDisposedException("something else"),
        Postgres(PostgresErrorCodes.UndefinedColumn),
        Postgres(PostgresErrorCodes.UniqueViolation),
    ];

    [Theory]
    [MemberData(nameof(Outages))]
    public async Task An_audit_write_lost_to_an_outage_is_tried_again_before_it_is_dead_lettered(
        Type messageType, Exception outage)
    {
        await using var audit = await DurableOutboxComposition.StartAsync("audit-observability");

        var rule = audit.FailuresOf(messageType).ShouldHaveSingleItem();

        rule.Match.Matches(outage).ShouldBeTrue();
        Enumerable.Range(1, Retries)
            .Select(attempt => rule.TryCreateContinuation(outage, new Envelope { Attempts = attempt }, out var next)
                ? next?.GetType().Name
                : "none")
            .ShouldAllBe(name => name == "RetryInlineContinuation");
    }

    [Theory]
    [MemberData(nameof(OtherFailures))]
    public async Task Any_other_failure_is_dead_lettered_at_once(Exception failure)
    {
        await using var audit = await DurableOutboxComposition.StartAsync("audit-observability");

        audit.FailuresOf(typeof(CameraRenamedV1)).ShouldNotContain(
            rule => rule.Match.Matches(failure), "waiting does not help, and the listener would be held for nothing");
    }

    private static PostgresException Postgres(string sqlState) => new("message", "FATAL", "FATAL", sqlState);
}
