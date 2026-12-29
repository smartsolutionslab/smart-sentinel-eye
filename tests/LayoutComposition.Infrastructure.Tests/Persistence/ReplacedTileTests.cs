using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests.Persistence;

public class ReplacedTileTests
{
    // An edited draft puts a new tile on the key of an old one. EF then clears every column the database
    // could generate, and a cleared span fails the save.
    [Fact]
    public void No_column_of_a_tile_is_left_to_the_database_to_generate()
    {
        var options = new DbContextOptionsBuilder<LayoutCompositionDbContext>().UseNpgsql("Host=unused").Options;
        using var context = new LayoutCompositionDbContext(options);

        var tile = context.Model.GetEntityTypes().Single(entityType => entityType.ClrType == typeof(Tile));

        tile.GetProperties()
            .Where(property => property.ValueGenerated != ValueGenerated.Never)
            .Select(property => property.Name)
            .ShouldBeEmpty();
    }
}
