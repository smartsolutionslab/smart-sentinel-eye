using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core mapping for the <see cref="EventAggregate"/> envelope (spec
/// 006 FR-001 / FR-012). The actual partitioning DDL is in the raw-SQL
/// migration; EF Core just maps the columns.
///
/// <para>
/// Composite primary key (fab_id, event_id, ingested_at) is required
/// because Postgres list-partitioning + range-partitioning needs the
/// partition keys in the PK, and in every other unique index too. So
/// nothing here rejects a second <c>(fab_id, event_id)</c>; the handlers
/// check before they insert (ADR-0153).
/// </para>
/// </summary>
public sealed class EventConfiguration : IEntityTypeConfiguration<EventAggregate>
{
    public void Configure(EntityTypeBuilder<EventAggregate> builder)
    {
        Ensure.That(builder).IsNotNull();

        builder.ToTable("events");
        builder.HasKey(eventEntity => new { eventEntity.Fab, eventEntity.Id, eventEntity.IngestedAt });

        ConfigureIdentityAndOriginColumns(builder);
        ConfigureTimePayloadVersionAndIgnores(builder);
    }

    private static void ConfigureIdentityAndOriginColumns(EntityTypeBuilder<EventAggregate> builder)
    {
        builder.Property(eventEntity => eventEntity.Id)
            .HasColumnName("event_id")
            .HasConversion(id => id.Value, value => EventIdentifier.From(value))
            .ValueGeneratedNever();

        builder.Property(eventEntity => eventEntity.Fab)
            .HasColumnName("fab_id")
            .HasMaxLength(FabIdentifier.MaximumLength)
            .HasConversion(fab => fab.Value, value => FabIdentifier.From(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.Source)
            .HasColumnName("source")
            .HasMaxLength(16)
            .HasConversion(source => source.Value, value => Source.From(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.Device)
            .HasColumnName("device_id")
            .HasMaxLength(DeviceIdentifier.MaximumLength)
            .HasConversion(device => device.Value, value => DeviceIdentifier.From(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.Kind)
            .HasColumnName("kind")
            .HasMaxLength(Kind.MaximumLength)
            .HasConversion(kind => kind.Value, value => Kind.From(value))
            .IsRequired();
    }

    private static void ConfigureTimePayloadVersionAndIgnores(EntityTypeBuilder<EventAggregate> builder)
    {
        builder.Property(eventEntity => eventEntity.OccurredAt)
            .HasColumnName("occurred_at")
            .HasConversion(occurredAt => occurredAt.Value, value => OccurredAt.From(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.IngestedAt)
            .HasColumnName("ingested_at")
            .HasConversion(ingestedAt => ingestedAt.Value, value => IngestedAt.From(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.Payload)
            .HasColumnName("payload")
            .HasColumnType("jsonb")
            .HasConversion(payload => payload.Value, value => Payload.FromStored(value))
            .IsRequired();

        builder.Property(eventEntity => eventEntity.Version)
            .HasColumnName("version")
            .HasConversion(version => version.Value, value => AggregateVersion.From(value))
            .IsConcurrencyToken()
            .IsRequired();

        builder.Ignore(eventEntity => eventEntity.PendingEvents);
    }
}
