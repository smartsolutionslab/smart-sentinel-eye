using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// The grid-cap migration against a scratch database: revisions written before the cap held are put in front of
/// <c>GridWithinCapCheckConstraints</c>, which deletes invalid drafts, archives invalid published revisions,
/// keeps already archived ones, and only then adds the constraints.
/// </summary>
[Collection(AspireCollection.Name)]
public class GridCapMigrationIntegrationTests(AspireFixture aspire)
{
    private const string LastMigrationBefore = "20261226072804_IndexPublishedRevisionByState";

    [Fact]
    public async Task The_migration_deletes_invalid_drafts_archives_invalid_published_revisions_and_keeps_the_rest()
    {
        var scratchDatabase = $"layout_composition_grid_cap_scratch_{Guid.CreateVersion7():N}";
        var baseConnectionString = await aspire.App.GetConnectionStringAsync(
            AspireFixture.LayoutCompositionConnectionName);
        baseConnectionString.ShouldNotBeNull(
            $"connection string '{AspireFixture.LayoutCompositionConnectionName}' was not provisioned by Aspire");

        NpgsqlConnectionStringBuilder scratchBuilder = new(baseConnectionString) { Database = scratchDatabase };

        await CreateScratchDatabaseAsync(baseConnectionString, scratchDatabase);
        try
        {
            DbContextOptionsBuilder<LayoutCompositionDbContext> optionsBuilder = new();
            optionsBuilder.UseNpgsql(scratchBuilder.ConnectionString);
            await using LayoutCompositionDbContext context = new(optionsBuilder.Options);

            var migrator = context.GetInfrastructure()
                .GetRequiredService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync(LastMigrationBefore);

            var draftOnly = await SeedChainAsync(context, "draft-only", (1, "Draft", 65536, 65536, 1));
            var publishedOnly = await SeedChainAsync(context, "published-only", (1, "Published", 2, int.MaxValue, 1));
            var archivedThenDraft = await SeedChainAsync(
                context, "archived-then-draft", (1, "Archived", 65536, 65536, 1), (2, "Draft", 65536, 65536, 1));
            var healthy = await SeedChainAsync(context, "healthy", (1, "Published", 2, 2, 1));
            var zeroSpan = await SeedChainAsync(context, "zero-span", (1, "Published", 2, 2, 0));
            var healthyBesideBadDraft = await SeedChainAsync(
                context, "healthy-beside-bad-draft", (1, "Published", 2, 2, 1), (2, "Draft", 0, 0, 1));
            var versionBefore = await VersionOfAsync(context, healthy);

            await context.Database.MigrateAsync();

            (await ChainExistsAsync(context, draftOnly)).ShouldBeFalse("a chain left without a revision is removed");
            (await StatesAsync(context, publishedOnly)).ShouldBe(["Archived"]);
            (await ChainIsArchivedAsync(context, publishedOnly)).ShouldBeTrue();
            (await StatesAsync(context, archivedThenDraft)).ShouldBe(["Archived"]);
            (await ChainIsArchivedAsync(context, archivedThenDraft)).ShouldBeTrue();
            (await StatesAsync(context, healthy)).ShouldBe(["Published"]);
            (await ChainIsArchivedAsync(context, healthy)).ShouldBeFalse();
            (await VersionOfAsync(context, healthy)).ShouldBe(versionBefore);
            (await StatesAsync(context, zeroSpan)).ShouldBe(["Archived"]);
            (await MinimumSpanAsync(context, zeroSpan)).ShouldBe(1);
            (await StatesAsync(context, healthyBesideBadDraft)).ShouldBe(["Published"]);
            (await ChainIsArchivedAsync(context, healthyBesideBadDraft)).ShouldBeFalse();
            (await VersionOfAsync(context, healthyBesideBadDraft)).ShouldBeGreaterThan(0);

            var refused = await Should.ThrowAsync<PostgresException>(() => SeedChainAsync(
                context, "late-invalid", (1, "Draft", 65536, 65536, 1)));
            refused.ConstraintName.ShouldBe("ck_layout_revisions_grid_within_cap");
        }
        finally
        {
            await DropScratchDatabaseAsync(baseConnectionString, scratchDatabase);
        }
    }

    private static async Task<Guid> SeedChainAsync(
        LayoutCompositionDbContext context,
        string name,
        params (int Number, string State, int Rows, int Cols, int Span)[] revisions)
    {
        var layoutIdentifier = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var by = Guid.CreateVersion7();
        var allArchived = revisions.All(revision => revision.State == "Archived");
        DateTimeOffset? chainArchived = allArchived ? now : null;

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO layouts (layout_id, fab, name, created_at, created_by, version, archived_at)
            VALUES ({layoutIdentifier}, 'dresden', {name}, {now}, {by}, 0, {chainArchived})
            """);

        foreach (var (number, state, rows, cols, span) in revisions)
        {
            var revisionIdentifier = Guid.CreateVersion7();
            DateTimeOffset? published = state == "Draft" ? null : now;
            DateTimeOffset? archived = state == "Archived" ? now : null;
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO layout_revisions (revision_id, layout_id, revision_number, state, created_at, created_by,
                                              published_at, archived_at, grid_rows, grid_cols)
                VALUES ({revisionIdentifier}, {layoutIdentifier}, {number}, {state}, {now}, {by},
                        {published}, {archived}, {rows}, {cols})
                """);
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO layout_revision_tiles (revision_id, "row", col, camera_id, row_span, col_span)
                VALUES ({revisionIdentifier}, 0, 0, {Guid.CreateVersion7()}, {span}, {span})
                """);
        }

        return layoutIdentifier;
    }

    private static async Task<bool> ChainExistsAsync(LayoutCompositionDbContext context, Guid layoutIdentifier) =>
        await context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*)::int AS \"Value\" FROM layouts WHERE layout_id = {0}", layoutIdentifier).SingleAsync() == 1;

    private static async Task<bool> ChainIsArchivedAsync(LayoutCompositionDbContext context, Guid layoutIdentifier) =>
        await context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*)::int AS \"Value\" FROM layouts WHERE layout_id = {0} AND archived_at IS NOT NULL",
            layoutIdentifier).SingleAsync() == 1;

    private static Task<int> VersionOfAsync(LayoutCompositionDbContext context, Guid layoutIdentifier) =>
        context.Database.SqlQueryRaw<int>(
            "SELECT version AS \"Value\" FROM layouts WHERE layout_id = {0}", layoutIdentifier).SingleAsync();

    private static Task<List<string>> StatesAsync(LayoutCompositionDbContext context, Guid layoutIdentifier) =>
        context.Database.SqlQueryRaw<string>(
            "SELECT state AS \"Value\" FROM layout_revisions WHERE layout_id = {0} ORDER BY revision_number",
            layoutIdentifier).ToListAsync();

    private static Task<int> MinimumSpanAsync(LayoutCompositionDbContext context, Guid layoutIdentifier) =>
        context.Database.SqlQueryRaw<int>(
            "SELECT LEAST(MIN(t.row_span), MIN(t.col_span)) AS \"Value\" FROM layout_revision_tiles t "
            + "JOIN layout_revisions r ON r.revision_id = t.revision_id WHERE r.layout_id = {0}",
            layoutIdentifier).SingleAsync();

    private static async Task CreateScratchDatabaseAsync(string baseConnectionString, string scratchDatabase)
    {
        NpgsqlConnectionStringBuilder adminBuilder = new(baseConnectionString) { Database = "postgres" };
        await using NpgsqlConnection admin = new(adminBuilder.ConnectionString);
        await admin.OpenAsync();
        await using var create = admin.CreateCommand();
        create.CommandText = $"CREATE DATABASE \"{scratchDatabase}\"";
        await create.ExecuteNonQueryAsync();
    }

    private static async Task DropScratchDatabaseAsync(string baseConnectionString, string scratchDatabase)
    {
        try
        {
            NpgsqlConnectionStringBuilder adminBuilder = new(baseConnectionString) { Database = "postgres" };
            await using NpgsqlConnection admin = new(adminBuilder.ConnectionString);
            await admin.OpenAsync();
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP DATABASE IF EXISTS \"{scratchDatabase}\" WITH (FORCE)";
            await drop.ExecuteNonQueryAsync();
        }
        catch (PostgresException)
        {
            // A leaked scratch database must not fail a test that already passed or failed on its merits.
        }
    }
}
