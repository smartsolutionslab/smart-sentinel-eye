using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SmartSentinelEye.AuditObservability.Application.Queries;
using SmartSentinelEye.AuditObservability.Application.Queries.Handlers;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using FabIdentifier = SmartSentinelEye.AuditObservability.Domain.AuditEvent.FabIdentifier;
using ResourceIdentifier = SmartSentinelEye.AuditObservability.Domain.AuditEvent.ResourceIdentifier;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

[Collection(AspireCollection.Name)]
public class AuditPagesContinueAtTheCursorIntegrationTests(AspireFixture aspire)
{
    private static readonly string Cursor = Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Create(
        CultureInfo.InvariantCulture,
        $"{DateTimeOffset.UtcNow.UtcTicks:D19}.{Guid.CreateVersion7():N}")));

    [Fact]
    public async Task The_next_page_of_a_search_starts_reading_at_the_cursor()
    {
        SearchAuditQuery query = new("munich", ["munich"], null, null, null, null, null, null, null, 50, Cursor);

        var plan = await PlanOfAsync(events => new SearchAuditQueryHandler(events).HandleAsync(query, CancellationToken.None));

        plan.ShouldContain(line => IsIndexRange(line, "occurred_at <="), string.Join('\n', plan));
    }

    [Fact]
    public async Task The_next_page_of_a_timeline_starts_reading_at_the_cursor()
    {
        GetResourceTimelineQuery query = new(
            "overlay",
            ResourceIdentifier.From(Guid.CreateVersion7().ToString()),
            FabIdentifier.From("munich"),
            null,
            null,
            50,
            Cursor);

        var plan = await PlanOfAsync(
            events => new GetResourceTimelineQueryHandler(events).HandleAsync(query, CancellationToken.None));

        plan.ShouldContain(line => IsIndexRange(line, "occurred_at >="), string.Join('\n', plan));
    }

    private static bool IsIndexRange(string line, string bound) =>
        line.Contains("Index Cond", StringComparison.Ordinal) && line.Contains(bound, StringComparison.Ordinal);

    private async Task<List<string>> PlanOfAsync(Func<AuditEventQuerySource, Task> read)
    {
        await using var database = await aspire.CreateAuditObservabilityDbContextAsync();
        PlanRecorder recorder = new();
        DbContextOptionsBuilder<AuditObservabilityDbContext> options = new();
        options.UseNpgsql(database.Database.GetConnectionString()).AddInterceptors(recorder);

        await using AuditObservabilityDbContext context = new(options.Options);
        await read(new AuditEventQuerySource(context));

        return recorder.Plan;
    }

    private sealed class PlanRecorder : DbCommandInterceptor
    {
        public List<string> Plan { get; } = [];

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            await using var setting = ((NpgsqlCommand)command).Clone();
            // The table is small here, where reading all of it is the cheaper plan.
            setting.CommandText = "SET enable_seqscan = off";
            setting.Parameters.Clear();
            await setting.ExecuteNonQueryAsync(cancellationToken);

            await using var planned = ((NpgsqlCommand)command).Clone();
            planned.CommandText = $"EXPLAIN {command.CommandText}";
            await using var reader = await planned.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                Plan.Add(reader.GetString(0));
            }

            return result;
        }
    }
}
