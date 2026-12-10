using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core mapping for the <see cref="RuleAggregate"/> (spec 007).
///
/// <para>
/// The discriminated <see cref="RuleAction"/> VO round-trips via a
/// single packed text column (<c>action_packed</c>) using
/// <see cref="RuleActionColumnConverter"/>. Same pattern as
/// spec 005's <c>VariableValue</c>.
/// </para>
/// </summary>
public sealed class RuleConfiguration : IEntityTypeConfiguration<RuleAggregate>
{
    public void Configure(EntityTypeBuilder<RuleAggregate> builder)
    {
        Ensure.That(builder).IsNotNull();

        ConfigureKey(builder);
        ConfigureScope(builder);
        ConfigureTrigger(builder);
        ConfigureBehaviour(builder);
        ConfigureCreation(builder);
        ConfigureLifecycle(builder);
        ConfigureIndexes(builder);
    }

    private static void ConfigureKey(EntityTypeBuilder<RuleAggregate> builder)
    {
        builder.ToTable("rules");
        builder.HasKey(rule => rule.Id);

        builder.Property(rule => rule.Id)
            .HasColumnName("rule_id")
            .HasConversion(id => id.Value, value => RuleIdentifier.From(value))
            .ValueGeneratedNever();
    }

    private static void ConfigureScope(EntityTypeBuilder<RuleAggregate> builder)
    {
        builder.Property(rule => rule.Fab)
            .HasColumnName("fab")
            .HasMaxLength(FabIdentifier.MaximumLength)
            .HasConversion(fab => fab.Value, value => FabIdentifier.From(value))
            .IsRequired();

        builder.Property(rule => rule.Name)
            .HasColumnName("name")
            .HasMaxLength(RuleName.MaximumLength)
            .HasConversion(name => name.Value, value => RuleName.From(value))
            .IsRequired();
    }

    private static void ConfigureTrigger(EntityTypeBuilder<RuleAggregate> builder)
    {
        builder.Property(rule => rule.TriggerSource)
            .HasColumnName("trigger_source")
            .HasMaxLength(TriggerSource.MaximumLength)
            .HasConversion(source => source.Value, value => TriggerSource.From(value))
            .IsRequired();

        builder.Property(rule => rule.TriggerKind)
            .HasColumnName("trigger_kind")
            .HasMaxLength(TriggerKind.MaximumLength)
            .HasConversion(kind => kind.Value, value => TriggerKind.From(value))
            .IsRequired();
    }

    private static void ConfigureBehaviour(EntityTypeBuilder<RuleAggregate> builder)
    {
        builder.Property(rule => rule.Predicate)
            .HasColumnName("predicate")
            .HasMaxLength(RulePredicate.MaximumLength)
            .HasConversion(predicate => predicate.Value, value => RulePredicate.From(value))
            .IsRequired();

        builder.Property(rule => rule.Action)
            .HasColumnName("action_packed")
            .HasColumnType("text")
            .HasConversion(
                action => RuleActionColumnConverter.ToColumn(action),
                value => RuleActionColumnConverter.FromColumn(value))
            .IsRequired();

        builder.Property(rule => rule.State)
            .HasColumnName("state")
            .HasMaxLength(16)
            .HasConversion(state => state.Value, value => RuleState.From(value))
            .IsRequired();
    }

    private static void ConfigureCreation(EntityTypeBuilder<RuleAggregate> builder)
    {
        // Owned reference onto the two columns the pair occupied. The
        // Navigation(...).IsRequired() line keeps them NOT NULL; without it the
        // model silently diverges from the schema (#2022).
        builder.OwnsOne(rule => rule.Creation, creation =>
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
        builder.Navigation(rule => rule.Creation).IsRequired();
    }

    private static void ConfigureLifecycle(EntityTypeBuilder<RuleAggregate> builder)
    {
        builder.Property(rule => rule.PublishedAt)
            .HasColumnName("published_at")
            .HasConversion(v => v!.Value, value => PublishedAt.From(value));
        builder.Property(rule => rule.ArchivedAt)
            .HasColumnName("archived_at")
            .HasConversion(v => v!.Value, value => ArchivedAt.From(value));

        builder.Property(rule => rule.Version)
            .HasColumnName("version")
            .HasConversion(version => version.Value, value => AggregateVersion.From(value))
            .IsConcurrencyToken()
            .IsRequired();
    }

    private static void ConfigureIndexes(EntityTypeBuilder<RuleAggregate> builder)
    {
        // FR-002 belt-and-braces: at most one non-Archived rule per
        // name *within a fab* (spec 013 FR-004). The application handler is
        // the authoritative source of truth; this partial unique index
        // prevents drift.
        //
        // The partial filter is preserved deliberately: archiving a rule has
        // always released its name for re-use, and scoping the index to a fab
        // must not quietly take that away.
        builder.HasIndex(rule => new { rule.Fab, rule.Name })
            .HasDatabaseName("ux_rules_fab_name_active")
            .IsUnique()
            .HasFilter("state <> 'Archived'");

        // Trigger lookup path used by the cache seeder. Fab leads, because
        // every lookup is now scoped to one (spec 013 FR-002).
        builder.HasIndex(rule => new { rule.Fab, rule.TriggerSource, rule.TriggerKind, rule.State })
            .HasDatabaseName("ix_rules_fab_trigger_state");

        builder.Ignore(rule => rule.PendingEvents);
    }
}

/// <summary>
/// Packs / unpacks a <see cref="RuleAction"/> for storage via a
/// single column. Format:
///   <c>SetVariableValue|&lt;variableName&gt;|&lt;valueExpression&gt;</c>
///   <c>HighlightOverlay|&lt;guid&gt;|&lt;durationMs&gt;</c>
///   <c>SwitchWallScene|&lt;wall:D&gt;|Next</c>
///   <c>SwitchWallScene|&lt;wall:D&gt;|Layout|&lt;layout:D&gt;</c>
/// The leading discriminator avoids cross-shape ambiguity.
/// </summary>
internal static class RuleActionColumnConverter
{
    private const string SetVariableValueTag = "SetVariableValue";
    private const string HighlightOverlayTag = "HighlightOverlay";
    private const string SwitchWallSceneTag = "SwitchWallScene";

    public static string ToColumn(RuleAction action) =>
        action switch
        {
            RuleAction.SetVariableValue setVariableValue =>
                $"{SetVariableValueTag}|{setVariableValue.VariableName}|{setVariableValue.ValueExpression}",
            RuleAction.HighlightOverlay highlightOverlay =>
                $"{HighlightOverlayTag}|{highlightOverlay.Overlay.Value:D}|{highlightOverlay.Duration.Value.ToString(CultureInfo.InvariantCulture)}",
            RuleAction.SwitchWallScene switchWallScene => ToColumn(switchWallScene),
            _ => throw new InvalidOperationException($"Unhandled RuleAction case: {action.GetType().Name}"),
        };

    private static string ToColumn(RuleAction.SwitchWallScene action) =>
        action.Target switch
        {
            SceneTarget.Next =>
                $"{SwitchWallSceneTag}|{action.Wall.Value:D}|{SceneTarget.NextLiteral}",
            SceneTarget.Layout layout =>
                $"{SwitchWallSceneTag}|{action.Wall.Value:D}|{SceneTarget.LayoutLiteral}|{layout.Value.Value:D}",
            _ => throw new InvalidOperationException($"Unhandled SceneTarget case: {action.Target.GetType().Name}"),
        };

    public static RuleAction FromColumn(string packed)
    {
        Ensure.That(packed).IsNotNull();
        var firstSep = packed.IndexOf('|', StringComparison.Ordinal);
        if (firstSep < 0)
        {
            throw new ArgumentException($"Malformed packed RuleAction '{packed}'.", nameof(packed));
        }
        var tag = packed[..firstSep];
        var remainder = packed[(firstSep + 1)..];

        return tag switch
        {
            SetVariableValueTag => ParseSetVariableValue(remainder),
            HighlightOverlayTag => ParseHighlightOverlay(remainder),
            SwitchWallSceneTag => ParseSwitchWallScene(remainder),
            _ => throw new ArgumentException($"Unknown RuleAction tag '{tag}'.", nameof(packed)),
        };
    }

    private static RuleAction.SetVariableValue ParseSetVariableValue(string remainder)
    {
        var sep = remainder.IndexOf('|', StringComparison.Ordinal);
        if (sep < 0)
        {
            throw new ArgumentException("SetVariableValue requires `<name>|<expression>`.", nameof(remainder));
        }
        return RuleAction.SetVariableValue.FromStored(remainder[..sep], remainder[(sep + 1)..]);
    }

    private static RuleAction.HighlightOverlay ParseHighlightOverlay(string remainder)
    {
        var sep = remainder.IndexOf('|', StringComparison.Ordinal);
        if (sep < 0)
        {
            throw new ArgumentException("HighlightOverlay requires `<guid>|<durationMs>`.", nameof(remainder));
        }
        if (!Guid.TryParseExact(remainder[..sep], "D", out var overlay))
        {
            throw new ArgumentException($"Malformed overlay guid '{remainder[..sep]}'.", nameof(remainder));
        }
        if (!int.TryParse(
            remainder[(sep + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var duration))
        {
            throw new ArgumentException($"Malformed durationMs '{remainder[(sep + 1)..]}'.", nameof(remainder));
        }
        return RuleAction.HighlightOverlay.From(overlay, duration);
    }

    private static RuleAction.SwitchWallScene ParseSwitchWallScene(string remainder)
    {
        var sep = remainder.IndexOf('|', StringComparison.Ordinal);
        if (sep < 0)
        {
            throw new ArgumentException("SwitchWallScene requires `<wall>|<target>[|<layout>]`.", nameof(remainder));
        }
        if (!Guid.TryParseExact(remainder[..sep], "D", out var wall))
        {
            throw new ArgumentException($"Malformed wall guid '{remainder[..sep]}'.", nameof(remainder));
        }

        var rest = remainder[(sep + 1)..];
        if (rest == SceneTarget.NextLiteral)
        {
            return RuleAction.SwitchWallScene.From(wall, SceneTarget.NextLiteral, null);
        }

        var layoutPrefix = $"{SceneTarget.LayoutLiteral}|";
        if (rest.StartsWith(layoutPrefix, StringComparison.Ordinal))
        {
            var layoutSegment = rest[layoutPrefix.Length..];
            if (!Guid.TryParseExact(layoutSegment, "D", out var layout))
            {
                throw new ArgumentException($"Malformed layout guid '{layoutSegment}'.", nameof(remainder));
            }
            return RuleAction.SwitchWallScene.From(wall, SceneTarget.LayoutLiteral, layout);
        }

        throw new ArgumentException($"Unknown SwitchWallScene target '{rest}'.", nameof(remainder));
    }
}
