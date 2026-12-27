using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core mapping for the <see cref="Variable"/> aggregate (spec 005).
///
/// <para>
/// The discriminated <see cref="VariableValue"/> VO round-trips via a
/// single packed column (<c>kind|wire</c>) using
/// <see cref="VariableValueColumnConverter"/>. Cheap to write, cheap
/// to read, and the kiosk path never queries it directly — the
/// reverse-index works off the in-memory variable repository.
/// </para>
///
/// <para>
/// Name uniqueness is enforced at the application layer (FR-005;
/// archived names are released for re-use) and is scoped to a fab
/// (spec 014). A partial unique index on non-archived rows backs it
/// belt-and-braces.
/// </para>
/// </summary>
public sealed class VariableConfiguration : IEntityTypeConfiguration<Variable>
{
    public void Configure(EntityTypeBuilder<Variable> builder)
    {
        Ensure.That(builder).IsNotNull();

        ConfigureTableAndIdentifier(builder);
        ConfigureScalarColumns(builder);
        ConfigureOwnedValues(builder);
        ConfigureVersionAndIndexes(builder);
    }

    private static void ConfigureTableAndIdentifier(EntityTypeBuilder<Variable> builder)
    {
        builder.ToTable("system_variables");
        builder.HasKey(variable => variable.Id);

        builder.Property(variable => variable.Id)
            .HasColumnName("variable_id")
            .HasConversion(id => id.Value, value => VariableIdentifier.From(value))
            .ValueGeneratedNever();
    }

    private static void ConfigureScalarColumns(EntityTypeBuilder<Variable> builder)
    {
        builder.Property(variable => variable.Fab)
            .HasColumnName("fab")
            .HasMaxLength(FabIdentifier.MaximumLength)
            .HasConversion(fab => fab.Value, value => FabIdentifier.From(value))
            .IsRequired();

        builder.Property(variable => variable.Name)
            .HasColumnName("name")
            .HasMaxLength(VariableName.MaximumLength)
            .HasConversion(name => name.Value, value => VariableName.FromStored(value))
            .IsRequired();

        builder.Property(variable => variable.Type)
            .HasColumnName("type")
            .HasMaxLength(16)
            .HasConversion(type => type.Value, value => VariableType.From(value))
            .IsRequired();

        builder.Property(variable => variable.State)
            .HasColumnName("state")
            .HasMaxLength(16)
            .HasConversion(state => state.Value, value => VariableState.From(value))
            .IsRequired();

        builder.Property(variable => variable.Value)
            .HasColumnName("value_packed")
            .HasMaxLength(512)
            .HasConversion(
                value => VariableValueColumnConverter.ToColumn(value),
                packed => VariableValueColumnConverter.FromColumn(packed))
            .IsRequired();
    }

    private static void ConfigureOwnedValues(EntityTypeBuilder<Variable> builder)
    {
        builder.OwnsOne(variable => variable.BooleanLabels, labels =>
        {
            labels.Property(label => label.TruthyLabel)
                .HasColumnName("truthy_label")
                .HasMaxLength(BooleanLabels.MaximumLength);
            labels.Property(label => label.FalsyLabel)
                .HasColumnName("falsy_label")
                .HasMaxLength(BooleanLabels.MaximumLength);
        });

        // Owned reference onto the two columns the pair occupied. The
        // Navigation(...).IsRequired() line keeps them NOT NULL; without it the
        // model silently diverges from the schema (#2022).
        builder.OwnsOne(variable => variable.Creation, creation =>
        {
            creation.Property(value => value.At)
                .HasColumnName("created_at")
                .HasConversion(at => at.Value, value => CreatedAt.From(value))
                .IsRequired();

            creation.Property(value => value.By)
                .HasColumnName("created_by")
                .HasConversion(by => by.Value, value => OperatorIdentifier.From(value))
                .IsRequired();
        });
        builder.Navigation(variable => variable.Creation).IsRequired();
    }

    private static void ConfigureVersionAndIndexes(EntityTypeBuilder<Variable> builder)
    {
        builder.Property(variable => variable.Version)
            .HasColumnName("version")
            .HasConversion(version => version.Value, value => AggregateVersion.From(value))
            .IsConcurrencyToken()
            .IsRequired();

        // FR-005 belt-and-braces: at most one non-Archived variable
        // per name *within a fab* (spec 014). The application-level
        // uniqueness check is the authoritative source of truth.
        //
        // The partial filter is kept: archiving has always released a name
        // for re-use, and scoping the index to a fab must not quietly take
        // that away.
        builder.HasIndex(variable => new { variable.Fab, variable.Name })
            .HasDatabaseName("ux_system_variables_fab_name_active")
            .IsUnique()
            .HasFilter("state <> 'Archived'");

        builder.Ignore(variable => variable.PendingEvents);
    }
}

/// <summary>
/// Packs / unpacks a <see cref="VariableValue"/> for storage via a
/// single column. Format: <c>"Kind|WireValue"</c>; e.g.
/// <c>"String|hello"</c>, <c>"Number|82.4"</c>, <c>"Boolean|true"</c>,
/// <c>"Unset|"</c>. Round-trip-safe with the wire-string per FR-007.
/// </summary>
internal static class VariableValueColumnConverter
{
    public static string ToColumn(VariableValue value) =>
        value switch
        {
            VariableValue.Unset => "Unset|",
            VariableValue.StringValue stringValue => "String|" + stringValue.Value,
            VariableValue.NumberValue numberValue => "Number|" + numberValue.ToWireString(),
            VariableValue.BooleanValue booleanValue => "Boolean|" + (booleanValue.Value ? "true" : "false"),
            _ => throw new InvalidOperationException("Unreachable VariableValue case."),
        };

    public static VariableValue FromColumn(string packed)
    {
        Ensure.That(packed).IsNotNull();
        var sep = packed.IndexOf('|', StringComparison.Ordinal);
        if (sep < 0)
        {
            throw new ArgumentException($"Malformed packed VariableValue '{packed}'.", nameof(packed));
        }

        var kind = packed[..sep];
        var wire = packed[(sep + 1)..];
        return kind switch
        {
            "Unset" => VariableValue.Unset.Instance,
            "String" => new VariableValue.StringValue(wire),
            // Not From: a row holding NaN or Infinity must still load so it can be overwritten.
            "Number" => new VariableValue.NumberValue(double.Parse(wire, NumberStyles.Float, CultureInfo.InvariantCulture)),
            "Boolean" => VariableValue.From(VariableType.Boolean, wire),
            _ => throw new ArgumentException($"Unknown packed VariableValue kind '{kind}'.", nameof(packed)),
        };
    }
}
