using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using SmartSentinelEye.Shared.Kernel;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core mapping for the <see cref="AuditEventEntity"/>. The
/// table is created as a TimescaleDB hypertable via raw SQL in
/// the initial migration (Timescale-specific catalog calls live
/// outside the EF model so plain PG tooling stays usable).
/// </summary>
public sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEventEntity>
{
    public void Configure(EntityTypeBuilder<AuditEventEntity> builder)
    {
        Ensure.That(builder).IsNotNull();

        ConfigureTableKeyAndTimestamps(builder);
        ConfigureFabAndEventKindColumns(builder);
        ConfigureResourceActorAndEventIdentifierColumns(builder);
        ConfigurePayloadAndSchemaVersion(builder);
        ConfigureIndexes(builder);
    }

    private static void ConfigureTableKeyAndTimestamps(EntityTypeBuilder<AuditEventEntity> builder)
    {
        builder.ToTable("audit_events");

        // Composite key including occurred_at: TimescaleDB requires the
        // partitioning column to be part of every unique index on a
        // hypertable (TS103). audit_id stays first so it reads as the
        // logical identity; occurred_at is carried for the partition.
        builder.HasKey(auditEvent => new { auditEvent.Id, auditEvent.OccurredAt });

        builder.Property(auditEvent => auditEvent.Id)
            .HasColumnName("audit_id")
            .HasConversion(id => id.Value, value => AuditEventIdentifier.From(value))
            .ValueGeneratedNever();

        builder.Property(auditEvent => auditEvent.OccurredAt)
            .HasColumnName("occurred_at")
            .HasConversion(occurredAt => occurredAt.Value, value => OccurredAt.From(value))
            .IsRequired();

        builder.Property(auditEvent => auditEvent.ReceivedAt)
            .HasColumnName("received_at")
            .HasConversion(receivedAt => receivedAt.Value, value => ReceivedAt.From(value))
            .IsRequired();

        // Spec 053. Nullable, and null is the normal state: these are written only
        // when the measurement switch is on, so an ordinary row is exactly what
        // it was before.
        builder.Property(auditEvent => auditEvent.HandlerEnteredAt)
            .HasColumnName("handler_entered_at")
            .HasConversion(enteredAt => enteredAt!.Value, value => HandlerEnteredAt.From(value));

        builder.Property(auditEvent => auditEvent.TransportReceivedAt)
            .HasColumnName("transport_received_at")
            .HasConversion(receivedAt => receivedAt!.Value, value => TransportReceivedAt.From(value));

        // **Supplied by the insert, not by a column default.** The value still
        // comes from the clock every service shares — it is written as
        // clock_timestamp() in the statement itself — but it cannot be a column
        // default: this table is a compressed hypertable, and adding a column
        // with a non-constant default to one is refused outright. That was found
        // by running the migration, not by reading about it.
        builder.Property(auditEvent => auditEvent.WrittenAt)
            .HasColumnName("written_at")
            .HasConversion(writtenAt => writtenAt!.Value, value => WrittenAt.From(value));
    }

    private static void ConfigureFabAndEventKindColumns(EntityTypeBuilder<AuditEventEntity> builder)
    {
        builder.Property(auditEvent => auditEvent.Fab)
            .HasColumnName("fab_id")
            .HasMaxLength(FabIdentifier.MaximumLength)
            .HasConversion(
                fab => fab == null ? null : fab.Value,
                value => value == null ? null : FabIdentifier.From(value));

        // Spec 306 (#2540). Written explicitly by AuditEventRepository's raw
        // insert — this mapping governs reads and the migration's column
        // shape, not the write path.
        builder.Property(auditEvent => auditEvent.FabAttribution)
            .HasColumnName("fab_attribution")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(auditEvent => auditEvent.EventKind)
            .HasColumnName("event_kind")
            .HasMaxLength(EventKind.MaximumLength)
            .HasConversion(kind => kind.Value, value => EventKind.From(value))
            .IsRequired();
    }

    private static void ConfigureResourceActorAndEventIdentifierColumns(EntityTypeBuilder<AuditEventEntity> builder)
    {
        builder.Property(auditEvent => auditEvent.ResourceKind)
            .HasColumnName("resource_kind")
            .HasMaxLength(32)
            .HasConversion(
                kind => kind == null ? null : kind.Value,
                value => value == null ? null : ResourceKind.From(value));

        builder.Property(auditEvent => auditEvent.ResourceIdentifier)
            .HasColumnName("resource_identifier")
            .HasMaxLength(ResourceIdentifier.MaximumLength)
            .HasConversion(
                resource => resource == null ? null : resource.Value,
                value => value == null ? null : ResourceIdentifier.From(value));

        builder.Property(auditEvent => auditEvent.Actor)
            .HasColumnName("actor_identifier")
            .HasConversion(actor => actor.Value, value => value == Guid.Empty ? ActorIdentifier.System : ActorIdentifier.From(value))
            .IsRequired();

        builder.Property(auditEvent => auditEvent.ActorUsername)
            .HasColumnName("actor_username")
            .HasMaxLength(ActorUsername.MaximumLength)
            .HasConversion(username => username!.Value, value => ActorUsername.From(value));

        builder.Property(auditEvent => auditEvent.EventIdentifier)
            .HasColumnName("event_identifier")
            .HasConversion(eventIdentifier => eventIdentifier.Value, value => EventIdentifier.From(value))
            .IsRequired();
    }

    private static void ConfigurePayloadAndSchemaVersion(EntityTypeBuilder<AuditEventEntity> builder)
    {
        // Owned reference onto the two columns the pair occupied. Both stay,
        // because payload_size_bytes is queried; the size is derived when a row
        // is built and read back from its column when one is loaded.
        builder.OwnsOne(auditEvent => auditEvent.Payload, payload =>
        {
            payload.Property(value => value.Content)
                .HasColumnName("payload")
                .HasColumnType("jsonb")
                .HasConversion(content => content.Value, value => AuditPayload.From(value))
                .IsRequired();

            payload.Property(value => value.Size)
                .HasColumnName("payload_size_bytes")
                .HasConversion(size => size.Value, value => PayloadSizeBytes.From(value))
                .IsRequired();
        });
        builder.Navigation(auditEvent => auditEvent.Payload).IsRequired();

        builder.Property(auditEvent => auditEvent.SchemaVersion)
            .HasColumnName("schema_version")
            .HasConversion(version => version.Value, value => SchemaVersion.From(value))
            .IsRequired();
    }

    private static void ConfigureIndexes(EntityTypeBuilder<AuditEventEntity> builder)
    {
        // Idempotency: Wolverine at-least-once redeliveries are absorbed
        // via INSERT ... ON CONFLICT. occurred_at is carried because TimescaleDB
        // forbids a unique index that omits the partitioning column (TS103).
        // Without NULLS NOT DISTINCT an event that names no fab would never
        // count as a duplicate.
        builder.HasIndex(auditEvent => new { auditEvent.EventIdentifier, auditEvent.OccurredAt, auditEvent.Fab })
            .HasDatabaseName("ux_audit_event_identifier")
            .IsUnique()
            .AreNullsDistinct(false);

        // Cross-cutting search.
        builder.HasIndex(auditEvent => new { auditEvent.Actor, auditEvent.OccurredAt })
            .HasDatabaseName("ix_audit_actor_occurred");


        builder.HasIndex(auditEvent => new { auditEvent.Fab, auditEvent.OccurredAt })
            .HasDatabaseName("ix_audit_fab_occurred");

        // The fab-neutral disjunct of the read scope.
        builder.HasIndex(auditEvent => auditEvent.OccurredAt)
            .HasDatabaseName("ix_audit_not_applicable_occurred")
            .HasFilter("fab_attribution = 'NotApplicable'");

        builder.HasIndex(auditEvent => new { auditEvent.EventKind, auditEvent.OccurredAt })
            .HasDatabaseName("ix_audit_kind_occurred");

        // Per-resource timeline.
        builder.HasIndex(auditEvent => new { auditEvent.ResourceKind, auditEvent.ResourceIdentifier, auditEvent.OccurredAt })
            .HasDatabaseName("ix_audit_resource_occurred");
    }
}
