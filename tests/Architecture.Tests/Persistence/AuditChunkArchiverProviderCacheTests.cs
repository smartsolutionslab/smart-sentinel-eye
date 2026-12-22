using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

public class AuditChunkArchiverProviderCacheTests
{
    private const int MoreThanTheProviderLimit = 21;

    [Fact]
    public async Task Archiver_harnesses_leave_room_for_another_context_in_the_process_wide_provider_cache()
    {
        for (var built = 0; built < MoreThanTheProviderLimit; built++)
        {
            var harness = AuditChunkArchiverHarness.Build();
            await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, CancellationToken.None);
        }

        // Detailed errors give these options a cache key no other test uses, so the lookup cannot be a hit.
        var options = new DbContextOptionsBuilder<AuditObservabilityDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .EnableDetailedErrors()
            .Options;

        Should.NotThrow(() => new AuditObservabilityDbContext(options).Dispose());
    }
}
