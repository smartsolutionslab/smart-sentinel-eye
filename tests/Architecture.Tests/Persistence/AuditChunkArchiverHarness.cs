using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// No Azure, no database: the real archiver runs over hand-written storage clients that record into one
/// <see cref="FakeBlobState"/>, a context factory whose connection open is suppressed and whose reader is a
/// <see cref="DataTable"/>, and a recording logger. The fakes observe both the single-shot upload and the staged
/// block upload, so no test here pins which of the two the archiver uses.
/// </summary>
internal sealed record AuditChunkArchiverHarness(
    AzureBlobAuditChunkArchiver Archiver,
    FakeBlobState Blob,
    RowsInterceptor Rows,
    Calls Calls)
{
    public const string ChunkIdentifier = "c0c0c0c0-0000-4000-8000-0000000000aa";
    public const string ContainerName = "audit-archive-under-test";
    public const string ObjectKey = "fab=_unscoped/year=2026/month=03/chunk-c0c0c0c00000400080000000000000aa.ndjson.gz";

    public static readonly AuditChunk Chunk = new(
        Guid.Parse(ChunkIdentifier),
        DateTimeOffset.Parse("2026-03-01T00:00:00Z", CultureInfo.InvariantCulture),
        DateTimeOffset.Parse("2026-03-08T00:00:00Z", CultureInfo.InvariantCulture));

    public static AuditChunkArchiverHarness Build(Func<DataTable>? table = null, int? failOnRow = null)
    {
        Calls calls = new();
        FakeBlobState blob = new(calls);
        FakeBlobClient blobClient = new(blob);
        FakeBlockBlobClient blockBlobClient = new(blob);
        FakeContainerClient container = new(calls, blobClient, blockBlobClient);
        FakeServiceClient service = new(calls, container);
        RowsInterceptor rows = new(calls, table ?? TwoRows);
        MaterializationInterceptor materialization = new(calls, failOnRow);
        var options = new DbContextOptionsBuilder<AuditObservabilityDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .AddInterceptors(new SuppressOpenInterceptor(), rows, materialization)
            // Each materialization interceptor needs its own EF provider; cached, they use up the process-wide limit.
            .EnableServiceProviderCaching(false)
            .Options;
        AzureBlobAuditChunkArchiver archiver = new(
            service,
            new Factory(options, calls),
            Options.Create(new AuditArchiveOptions { ContainerName = ContainerName }),
            new RecordingLogger(calls));
        return new AuditChunkArchiverHarness(archiver, blob, rows, calls);
    }

    public static string[] CallsBeforeTheProbe() =>
    [
        "GetBlobContainerClient(audit-archive-under-test)",
        "CreateIfNotExists",
        "Blob(" + ObjectKey + ")",
        "GetProperties",
    ];

    public static string[] CallsAfterTheProbe(params string[] following) => [.. CallsBeforeTheProbe(), .. following];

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

    /// <summary>Every entry the harness observed, except the read-side ones (<c>SELECT</c>, <c>row</c>, <c>tracked</c>) and <c>Stage</c>.</summary>
    public string[] StorageCalls() =>
        [.. Calls.Entries.Where(entry => entry is not ("SELECT" or "Stage" or "row" or "tracked"))];
}

internal sealed class Calls
{
    public List<string> Entries { get; } = [];
}

internal sealed record StoragePiece(int Bytes, StorageChecksumAlgorithm? Validation);

/// <summary>The one blob the fakes stand in for, whether it is reached as a <c>BlobClient</c> or a <c>BlockBlobClient</c>.</summary>
internal sealed class FakeBlobState(Calls calls)
{
    private readonly Dictionary<string, byte[]> staged = [];

    public Exception? ProbeFailsWith { get; set; }

    public Exception? StageFailsWith { get; set; }

    /// <summary>Thrown by the first <c>Stage</c> only; used with <see cref="LaterStagesFailWith"/>.</summary>
    public Exception? FirstStageFailsWith { get; set; }

    /// <summary>Thrown by every <c>Stage</c> after the first, when <see cref="FirstStageFailsWith"/> is set.</summary>
    public Exception? LaterStagesFailWith { get; set; }

    public List<string> StagedBlockIdentifiers { get; } = [];

    /// <summary>The token each <c>Stage</c> call received, in call order.</summary>
    public List<CancellationToken> StageTokens { get; } = [];

    /// <summary>Invoked after a <c>Stage</c> call is recorded, with the number of stage calls so far.</summary>
    public Action<int>? AfterStageRecorded { get; set; }

    public Exception? CommitFailsWith { get; set; }

    public byte[]? StoredHash { get; set; }

    public bool BlobPresent { get; set; }

    public byte[]? CommittedBytes { get; private set; }

    public string? CommittedContentType { get; private set; }

    public byte[]? CommittedContentHash { get; private set; }

    public List<StoragePiece> Pieces { get; } = [];

    public Response<BlobProperties> Probe()
    {
        calls.Entries.Add("GetProperties");
        if (ProbeFailsWith is not null)
        {
            throw ProbeFailsWith;
        }

        if (!BlobPresent)
        {
            throw new RequestFailedException(404, "The specified blob does not exist.");
        }

        return Response.FromValue(BlobsModelFactory.BlobProperties(contentHash: StoredHash), null!);
    }

    public async Task<Response<BlobContentInfo>> UploadAsync(
        Stream content,
        BlobUploadOptions options,
        CancellationToken cancellationToken)
    {
        calls.Entries.Add("Commit");
        using MemoryStream copy = new();
        await content.CopyToAsync(copy, cancellationToken);
        var bytes = copy.ToArray();
        Pieces.Add(new StoragePiece(bytes.Length, options.TransferValidation?.ChecksumAlgorithm));
        CommittedBytes = bytes;
        CommittedContentType = options.HttpHeaders.ContentType;
        CommittedContentHash = options.HttpHeaders.ContentHash;

        return CommitFailsWith is null ? Info() : throw CommitFailsWith;
    }

    public async Task<Response<BlockInfo>> StageBlockAsync(
        string blockId,
        Stream content,
        BlockBlobStageBlockOptions? options,
        CancellationToken cancellationToken)
    {
        calls.Entries.Add("Stage");
        StageTokens.Add(cancellationToken);
        AfterStageRecorded?.Invoke(StageTokens.Count);
        using MemoryStream copy = new();
        await content.CopyToAsync(copy, CancellationToken.None);
        var bytes = copy.ToArray();
        Pieces.Add(new StoragePiece(bytes.Length, options?.TransferValidation?.ChecksumAlgorithm));
        StagedBlockIdentifiers.Add(blockId);
        if (FirstStageFailsWith is not null)
        {
            throw StagedBlockIdentifiers.Count == 1 ? FirstStageFailsWith : LaterStagesFailWith ?? FirstStageFailsWith;
        }

        if (StageFailsWith is not null)
        {
            throw StageFailsWith;
        }

        staged[blockId] = bytes;
        return Response.FromValue(BlobsModelFactory.BlockInfo(null, null, null), null!);
    }

    public Response<BlobContentInfo> CommitBlockList(IEnumerable<string> blockIds, CommitBlockListOptions? options)
    {
        calls.Entries.Add("Commit");
        using MemoryStream joined = new();
        foreach (var blockId in blockIds)
        {
            joined.Write(staged[blockId]);
        }

        CommittedBytes = joined.ToArray();
        CommittedContentType = options?.HttpHeaders?.ContentType;
        CommittedContentHash = options?.HttpHeaders?.ContentHash;

        return CommitFailsWith is null ? Info() : throw CommitFailsWith;
    }

    private static Response<BlobContentInfo> Info() =>
        Response.FromValue(
            BlobsModelFactory.BlobContentInfo(ETag.All, DateTimeOffset.UnixEpoch, null, null, null, null, 0),
            null!);
}

internal sealed class FakeBlobClient(FakeBlobState state) : BlobClient
{
    public override Task<Response<BlobProperties>> GetPropertiesAsync(
        BlobRequestConditions? conditions = null,
        CancellationToken cancellationToken = default) => Task.FromResult(state.Probe());

    public override Task<Response<BlobContentInfo>> UploadAsync(
        Stream content,
        BlobUploadOptions options,
        CancellationToken cancellationToken = default) => state.UploadAsync(content, options, cancellationToken);
}

internal sealed class FakeBlockBlobClient(FakeBlobState state) : BlockBlobClient
{
    public override Task<Response<BlobProperties>> GetPropertiesAsync(
        BlobRequestConditions? conditions = null,
        CancellationToken cancellationToken = default) => Task.FromResult(state.Probe());

    public override Task<Response<BlockInfo>> StageBlockAsync(
        string base64BlockId,
        Stream content,
        BlockBlobStageBlockOptions? options = null,
        CancellationToken cancellationToken = default) =>
        state.StageBlockAsync(base64BlockId, content, options, cancellationToken);

    public override Task<Response<BlobContentInfo>> CommitBlockListAsync(
        IEnumerable<string> base64BlockIds,
        CommitBlockListOptions? options,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(state.CommitBlockList(base64BlockIds, options));
}

internal sealed class FakeServiceClient(Calls calls, BlobContainerClient container) : BlobServiceClient
{
    public override BlobContainerClient GetBlobContainerClient(string blobContainerName)
    {
        calls.Entries.Add($"GetBlobContainerClient({blobContainerName})");
        return container;
    }
}

internal sealed class FakeContainerClient(Calls calls, BlobClient blob, BlockBlobClient blockBlob) : BlobContainerClient
{
    public override Task<Response<BlobContainerInfo>> CreateIfNotExistsAsync(
        PublicAccessType publicAccessType = PublicAccessType.None,
        IDictionary<string, string>? metadata = null,
        BlobContainerEncryptionScopeOptions? encryptionScopeOptions = null,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add("CreateIfNotExists");
        return Task.FromResult(
            Response.FromValue(BlobsModelFactory.BlobContainerInfo(ETag.All, DateTimeOffset.UnixEpoch), null!));
    }

    public override BlobClient GetBlobClient(string blobName)
    {
        calls.Entries.Add($"Blob({blobName})");
        return blob;
    }

    protected override BlockBlobClient GetBlockBlobClientCore(string blobName)
    {
        calls.Entries.Add($"Blob({blobName})");
        return blockBlob;
    }
}

internal sealed class RecordingLogger(Calls calls) : ILogger<AzureBlobAuditChunkArchiver>
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        calls.Entries.Add($"log {logLevel}: {formatter(state, exception)}");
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
