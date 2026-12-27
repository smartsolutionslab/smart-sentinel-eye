using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartSentinelEye.OverlayDesigner.Application.Queries;
using SmartSentinelEye.OverlayDesigner.Application.Queries.Handlers;
using SmartSentinelEye.OverlayDesigner.Infrastructure.Persistence;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// Trimming the content after loading it gives the same answer and saves almost no time, so only
/// the generated SQL can show that the database does not read it.
/// </summary>
public class ListOverlaysQuerySqlTests
{
    private sealed class SuppressOpenInterceptor : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) => new(InterceptionResult.Suppress());
    }

    private sealed class CaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Readers { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Readers.Add(command.CommandText);
            using DataTable empty = new();

            return new(InterceptionResult<DbDataReader>.SuppressWithResult(empty.CreateDataReader()));
        }
    }

    [Fact]
    public async Task The_full_list_is_one_statement_that_does_not_read_the_content_of_superseded_revisions()
    {
        CaptureInterceptor capture = new();
        var options = new DbContextOptionsBuilder<OverlayDesignerDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .AddInterceptors(new SuppressOpenInterceptor(), capture)
            .Options;
        await using OverlayDesignerDbContext context = new(options);
        ListOverlaysQueryHandler handler = new(new OverlayQuerySource(context));

        await handler.HandleAsync(new ListOverlaysQuery(State: null), CancellationToken.None);

        var sql = capture.Readers.ShouldHaveSingleItem();
        sql.ShouldContain("overlay_revision_elements");
        sql.ShouldContain("state <> @Archived");
    }
}
