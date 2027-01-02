using System.Globalization;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Domain.Tests.Wall.Builders;

/// <summary>
/// Fluent builder for <c>Wall</c> aggregates in tests (ADR-0054, spec 258
/// plan.md §2). Sensible default: the smallest legal scene set (PD-5,
/// MinScenes = 2), two freshly-minted <see cref="LayoutIdentifier"/>s.
/// </summary>
public sealed class WallBuilder
{
    private FabIdentifier fab = FabIdentifier.From("munich");
    private Domain.Wall.WallName name = Domain.Wall.WallName.From("Line 3 rotation");
    private IReadOnlyList<LayoutIdentifier> scenes = [LayoutIdentifier.New(), LayoutIdentifier.New()];
    private OperatorIdentifier createdBy = OperatorIdentifier.From(Guid.CreateVersion7());
    private IClock clock = new FakeClock(
        DateTimeOffset.Parse("2026-05-26T10:00:00Z", CultureInfo.InvariantCulture));

    public WallBuilder WithFab(FabIdentifier value)
    {
        fab = value;
        return this;
    }

    public WallBuilder Named(string value)
    {
        name = Domain.Wall.WallName.From(value);
        return this;
    }

    public WallBuilder WithScenes(IReadOnlyList<LayoutIdentifier> value)
    {
        scenes = value;
        return this;
    }

    public WallBuilder CreatedBy(OperatorIdentifier value)
    {
        createdBy = value;
        return this;
    }

    public WallBuilder At(DateTimeOffset moment)
    {
        clock = new FakeClock(moment);
        return this;
    }

    public Domain.Wall.Wall Build() => Domain.Wall.Wall.Create(fab, name, scenes, createdBy, clock);

    public IClock Clock => clock;

    public OperatorIdentifier Operator => createdBy;

    public IReadOnlyList<LayoutIdentifier> Scenes => scenes;

    public FabIdentifier Fab => fab;
}
