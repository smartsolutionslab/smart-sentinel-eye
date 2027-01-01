using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>Answers every query for audit rows with the same made-up ones, so that a store can be tested without a database.</summary>
internal sealed class AuditRowsInMemory : IDbContextFactory<AuditObservabilityDbContext>
{
    private readonly DbContextOptions<AuditObservabilityDbContext> options;

    public AuditRowsInMemory(int count, DateTimeOffset from)
    {
        options = new DbContextOptionsBuilder<AuditObservabilityDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .AddInterceptors(new NeverOpens(), new AnswersFrom(Rows(count, from)))
            .Options;
    }

    /// <summary>Runs each time the rows are about to be read.</summary>
    public Func<Task> BeforeRows { get; init; } = () => Task.CompletedTask;

    public AuditObservabilityDbContext CreateDbContext() => new(options);

    public async Task<AuditObservabilityDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        await BeforeRows();
        return CreateDbContext();
    }

    private static DataTable Rows(int count, DateTimeOffset from)
    {
        DataTable table = new() { Locale = CultureInfo.InvariantCulture };
        (string Name, Type Type)[] columns =
        [
            ("audit_id", typeof(Guid)),
            ("occurred_at", typeof(DateTimeOffset)),
            ("actor_identifier", typeof(Guid)),
            ("actor_username", typeof(string)),
            ("event_identifier", typeof(Guid)),
            ("event_kind", typeof(string)),
            ("fab_id", typeof(string)),
            ("fab_attribution", typeof(string)),
            ("handler_entered_at", typeof(DateTimeOffset)),
            ("received_at", typeof(DateTimeOffset)),
            ("resource_identifier", typeof(string)),
            ("resource_kind", typeof(string)),
            ("schema_version", typeof(short)),
            ("transport_received_at", typeof(DateTimeOffset)),
            ("written_at", typeof(DateTimeOffset)),
            ("payload", typeof(string)),
            ("payload_size_bytes", typeof(int)),
        ];
        foreach (var (name, type) in columns)
        {
            table.Columns.Add(name, type);
        }

        for (var number = 0; number < count; number++)
        {
            table.Rows.Add(
                Guid.CreateVersion7(), from.AddSeconds(number), Guid.Empty, DBNull.Value, Guid.CreateVersion7(),
                "CameraRegisteredV1", "munich", "Resolved", DBNull.Value, from.AddSeconds(number + 1), "cam-7", "camera",
                (short)1, DBNull.Value, DBNull.Value, $$"""{"n":{{number}}}""", 8);
        }

        return table;
    }

    private sealed class NeverOpens : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) => new(InterceptionResult.Suppress());
    }

    private sealed class AnswersFrom(DataTable rows) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) =>
            new(InterceptionResult<DbDataReader>.SuppressWithResult(rows.CreateDataReader()));
    }
}
