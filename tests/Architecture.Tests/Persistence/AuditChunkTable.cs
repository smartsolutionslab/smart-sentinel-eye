using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>Rows of a chunk as a table, which stands in for the database.</summary>
internal static class AuditChunkTable
{
    public static readonly AuditChunk Chunk = new(
        Guid.Parse("c0c0c0c0-0000-4000-8000-0000000000aa"),
        DateTimeOffset.Parse("2026-03-01T00:00:00Z", CultureInfo.InvariantCulture),
        DateTimeOffset.Parse("2026-03-08T00:00:00Z", CultureInfo.InvariantCulture));

    public static DataTable EmptyTable() => new();

    public static DataTable TwoRows()
    {
        var table = ColumnedTable();
        table.Rows.Add(
            Guid.Parse("b1000000-0000-4000-8000-000000000001"),
            DateTimeOffset.Parse("2026-03-02T08:00:00Z", CultureInfo.InvariantCulture),
            Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001"),
            "alice@munich.test",
            Guid.Parse("e1e1e1e1-0000-4000-8000-000000000002"),
            "CameraRegisteredV1",
            "munich",
            "Resolved",
            DBNull.Value,
            DateTimeOffset.Parse("2026-03-02T08:00:01Z", CultureInfo.InvariantCulture),
            "cam-7",
            "camera",
            (short)1,
            DBNull.Value,
            DBNull.Value,
            """{"camera":"cam-7"}""",
            18);
        table.Rows.Add(
            Guid.Parse("b2000000-0000-4000-8000-000000000003"),
            DateTimeOffset.Parse("2026-03-03T09:30:00Z", CultureInfo.InvariantCulture),
            Guid.Empty,
            DBNull.Value,
            Guid.Parse("e2e2e2e2-0000-4000-8000-000000000004"),
            "OverlayPublishedV1",
            DBNull.Value,
            "Unresolved",
            DBNull.Value,
            DateTimeOffset.Parse("2026-03-03T09:30:02Z", CultureInfo.InvariantCulture),
            DBNull.Value,
            DBNull.Value,
            (short)1,
            DBNull.Value,
            DBNull.Value,
            "{}",
            2);
        return table;
    }

    public static string Gunzip(byte[] bytes)
    {
        using MemoryStream source = new(bytes);
        using GZipStream gzip = new(source, CompressionMode.Decompress);
        using StreamReader reader = new(gzip, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    public static byte[] Md5Of(byte[] bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hash.AppendData(bytes);
        return hash.GetHashAndReset();
    }

    public static DataTable ColumnedTable()
    {
        var table = EmptyTable();
        table.Columns.Add("audit_id", typeof(Guid));
        table.Columns.Add("occurred_at", typeof(DateTimeOffset));
        table.Columns.Add("actor_identifier", typeof(Guid));
        table.Columns.Add("actor_username", typeof(string));
        table.Columns.Add("event_identifier", typeof(Guid));
        table.Columns.Add("event_kind", typeof(string));
        table.Columns.Add("fab_id", typeof(string));
        table.Columns.Add("fab_attribution", typeof(string));
        table.Columns.Add("handler_entered_at", typeof(DateTimeOffset));
        table.Columns.Add("received_at", typeof(DateTimeOffset));
        table.Columns.Add("resource_identifier", typeof(string));
        table.Columns.Add("resource_kind", typeof(string));
        table.Columns.Add("schema_version", typeof(short));
        table.Columns.Add("transport_received_at", typeof(DateTimeOffset));
        table.Columns.Add("written_at", typeof(DateTimeOffset));
        table.Columns.Add("payload", typeof(string));
        table.Columns.Add("payload_size_bytes", typeof(int));
        return table;
    }
}

internal sealed class Calls
{
    public List<string> Entries { get; } = [];
}

internal sealed class SuppressOpenInterceptor : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result) => InterceptionResult.Suppress();

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default) => new(InterceptionResult.Suppress());
}

internal sealed class RowsInterceptor(Calls calls, Func<DataTable> table) : DbCommandInterceptor
{
    public string? CommandText { get; private set; }

    public List<string> Parameters { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add("SELECT");
        CommandText = command.CommandText.Replace("\r\n", "\n", StringComparison.Ordinal);
        Parameters.AddRange(command.Parameters.Cast<DbParameter>().Select(parameter =>
            $"{parameter.ParameterName}={Convert.ToString(parameter.Value, CultureInfo.InvariantCulture)}"));
        return new(InterceptionResult<DbDataReader>.SuppressWithResult(table().CreateDataReader()));
    }
}

/// <summary>Logs <c>row</c> as each entity is read, and throws on the <paramref name="failOnRow"/>-th one when given.</summary>
internal sealed class MaterializationInterceptor(Calls calls, int? failOnRow) : IMaterializationInterceptor
{
    private int rows;

    public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
    {
        if (entity.GetType().Name != "AuditEvent")
        {
            return entity;
        }

        calls.Entries.Add("row");
        rows++;
        return rows == failOnRow
            ? throw new InvalidOperationException("the read failed part way")
            : entity;
    }
}

internal sealed class Factory(DbContextOptions<AuditObservabilityDbContext> options, Calls calls)
    : IDbContextFactory<AuditObservabilityDbContext>
{
    public AuditObservabilityDbContext CreateDbContext()
    {
        AuditObservabilityDbContext context = new(options);
        context.ChangeTracker.Tracked += (_, _) => calls.Entries.Add("tracked");
        return context;
    }
}
