using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartSentinelEye.EventIngestion.Application.Queries;
using SmartSentinelEye.EventIngestion.Application.Queries.Handlers;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using DeadLetter = SmartSentinelEye.EventIngestion.Domain.DeadLetter.DeadLetter;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public class LargeEventTablesIntegrationTests(AspireFixture aspire)
{
    private const int MoreThanOneBatch = 10_001;

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    [Theory]
    [InlineData("munich")]
    [InlineData("munich", "dresden")]
    public async Task The_newest_events_are_read_in_index_order_instead_of_sorting_the_whole_table(params string[] fabs)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        ListEventsQuery query = new([.. fabs.Select(FabIdentifier.From)], null, null, null, null, null, null, null, 100, null);
        var listing = ListEventsQueryHandler.BuildPagedQuery(database.Events, query, cursor: null, 100);

        var plan = await PlanWithoutSequentialScansAsync(database, listing);

        // "Presorted Key" is only planned when an index already delivers the rows by ingested_at.
        plan.ShouldContain(line => line.Contains("Presorted Key", StringComparison.Ordinal), string.Join('\n', plan));
    }

    [Fact]
    public async Task No_two_indexes_on_the_events_hold_the_same_columns()
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();

        var repeated = await database.Database
            .SqlQuery<string>($"""
                SELECT string_agg(indexrelid::regclass::text, ', ' ORDER BY indexrelid) AS "Value"
                FROM pg_index
                WHERE indrelid = 'events'::regclass
                GROUP BY indkey::text
                HAVING count(*) > 1
                """)
            .ToListAsync();

        repeated.ShouldBeEmpty("every event is written into each of these indexes");
    }

    [Fact]
    public async Task A_promotion_that_breaks_off_keeps_the_rows_it_already_promoted_and_a_retry_finishes_them()
    {
        var kind = Kind.From($"Held{Guid.CreateVersion7():N}");
        await SeedHeldAsync(kind, MoreThanOneBatch);

        await using (var interrupted = await ContextWithAsync(new FailingAfterFirstStatement()))
        {
            await Should.ThrowAsync<InvalidOperationException>(
                () => new DeadLetterRepository(interrupted, new NotUsed()).PromoteHeldAsync(Munich, kind, CancellationToken.None));
        }

        var leftAfterFirstTry = await HeldAsync(kind);
        leftAfterFirstTry.ShouldBe(1);

        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var promoted = await new DeadLetterRepository(database, new NotUsed()).PromoteHeldAsync(Munich, kind, CancellationToken.None);

        promoted.ShouldBe(1);
        (await HeldAsync(kind)).ShouldBe(0);
    }

    [Fact]
    public async Task A_promotion_larger_than_one_batch_promotes_every_held_row_and_counts_them_all()
    {
        var kind = Kind.From($"Held{Guid.CreateVersion7():N}");
        await SeedHeldAsync(kind, MoreThanOneBatch);

        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var promoted = await new DeadLetterRepository(database, new NotUsed()).PromoteHeldAsync(Munich, kind, CancellationToken.None);

        promoted.ShouldBe(MoreThanOneBatch);
        (await HeldAsync(kind)).ShouldBe(0);
    }

    private static async Task<List<string>> PlanWithoutSequentialScansAsync(
        EventIngestionDbContext database,
        IQueryable<EventAggregate> listing)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        // The table is nearly empty here, where reading and sorting all of it is the cheaper plan.
        await database.Database.ExecuteSqlAsync($"SET LOCAL enable_seqscan = off");
        await database.Database.ExecuteSqlAsync($"SET LOCAL enable_bitmapscan = off");
        await database.Database.ExecuteSqlAsync($"SET LOCAL enable_sort = off");

        await using var command = listing.CreateDbCommand();
        command.CommandText = $"EXPLAIN {command.CommandText}";
        List<string> plan = [];
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            plan.Add(reader.GetString(0));
        }

        return plan;
    }

    private async Task SeedHeldAsync(Kind kind, int count)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        SystemClock clock = new();
        for (var row = 0; row < count; row++)
        {
            database.DeadLetters.Add(DeadLetter.Capture(
                DeliveryTopic.From("fab/munich/plc/station-4"),
                Munich,
                RawPayload.From("{}"),
                RejectionReason.From("unknown event type"),
                DeadLetterReason.UnknownEventType,
                kind,
                clock,
                EventIdentifier.New()));
        }

        await database.SaveChangesAsync();
    }

    private async Task<int> HeldAsync(Kind kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.DeadLetters.CountAsync(
            deadLetter => deadLetter.Kind == kind && deadLetter.State == HoldState.Held);
    }

    private async Task<EventIngestionDbContext> ContextWithAsync(IInterceptor interceptor)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        DbContextOptionsBuilder<EventIngestionDbContext> options = new();
        options.UseNpgsql(database.Database.GetConnectionString()).AddInterceptors(interceptor);
        return new EventIngestionDbContext(options.Options);
    }

    private sealed class NotUsed : ITransactionalCommit
    {
        public Task CommitAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FailingAfterFirstStatement : DbCommandInterceptor
    {
        private int statements;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            statements++;
            return statements == 1
                ? ValueTask.FromResult(result)
                : throw new InvalidOperationException("the connection broke off");
        }
    }
}
