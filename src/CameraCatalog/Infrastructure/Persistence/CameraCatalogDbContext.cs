using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Infrastructure.Persistence;

/// <summary>
/// EF Core context for the Camera Catalog bounded context (ADR-0009). Owns
/// the camera aggregate's table; Wolverine outbox tables are auto-managed in
/// a sibling schema configured by AddWolverineForContext (ADR-0088).
/// </summary>
public sealed class CameraCatalogDbContext(DbContextOptions<CameraCatalogDbContext> options)
    : DbContext(options)
{
    public DbSet<Camera> Cameras => Set<Camera>();

    /// <summary>
    /// Postgres' own <c>upper()</c>, which also computes the normalised name column. A name compared
    /// with that column goes through it too: .NET folds some letters, such as ß, differently.
    /// </summary>
    public static string Upper(string value) =>
        throw new InvalidOperationException("Upper is only translated to SQL.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        Ensure.That(modelBuilder).IsNotNull();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CameraCatalogDbContext).Assembly);
        modelBuilder.HasDbFunction(() => Upper(default!)).HasName("upper").IsBuiltIn();
    }
}
