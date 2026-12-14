using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Configurations;

// A table of its own because a unique index on the partitioned events table must include ingested_at.
public sealed class EventKeyConfiguration : IEntityTypeConfiguration<EventKey>
{
    public const string PrimaryKeyName = "pk_event_keys";

    public void Configure(EntityTypeBuilder<EventKey> builder)
    {
        Ensure.That(builder).IsNotNull();

        builder.ToTable("event_keys");
        builder.HasKey(key => new { key.Fab, key.Event }).HasName(PrimaryKeyName);

        builder.Property(key => key.Event)
            .HasColumnName("event_id")
            .HasConversion(id => id.Value, value => EventIdentifier.From(value))
            .ValueGeneratedNever();

        builder.Property(key => key.Fab)
            .HasColumnName("fab_id")
            .HasMaxLength(FabIdentifier.MaximumLength)
            .HasConversion(fab => fab.Value, value => FabIdentifier.From(value))
            .IsRequired();

        builder.Property(key => key.IngestedAt)
            .HasColumnName("ingested_at")
            .HasConversion(ingestedAt => ingestedAt.Value, value => IngestedAt.From(value))
            .IsRequired();
    }
}
