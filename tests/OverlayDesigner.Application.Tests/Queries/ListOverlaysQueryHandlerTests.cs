using System.Globalization;
using SmartSentinelEye.OverlayDesigner.Application.Queries;
using SmartSentinelEye.OverlayDesigner.Application.Queries.Handlers;
using SmartSentinelEye.OverlayDesigner.Application.Tests.Fakes;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.OverlayDesigner.Domain.Tests.Overlay.Builders;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.OverlayDesigner.Application.Tests.Queries;

public class ListOverlaysQueryHandlerTests
{
    private static readonly DateTimeOffset FixedMoment =
        DateTimeOffset.Parse("2026-05-27T10:00:00Z", CultureInfo.InvariantCulture);

    private static (InMemoryOverlayRepository repo, IOverlayQuerySource source) BuildSource()
    {
        InMemoryOverlayRepository repo = new();
        return (repo, new InMemoryOverlayQuerySource(repo));
    }

    private static Overlay Seed(InMemoryOverlayRepository overlays, string name, FakeClock clock)
    {
        var overlay = new OverlayBuilder()
            .At(clock.UtcNow)
            .Named(name)
            .WithLabel(OverlayElement.TextElement("Hello", 32, NormalizedPosition.From(0.1m, 0.1m), NormalizedSize.From(0.3m, 0.08m), OverlayColor.Default))
            .Build();
        overlays.Add(overlay);
        return overlay;
    }

    [Fact]
    public async Task With_no_filter_returns_every_chain_with_full_revision_history()
    {
        (var repo, var source) = BuildSource();
        FakeClock clock = new(FixedMoment);
        Seed(repo, "Line-1", clock);
        Seed(repo, "Line-2", clock);

        ListOverlaysQueryHandler handler = new(source);
        var result = await handler.HandleAsync(
            new ListOverlaysQuery(null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Chains.Count.ShouldBe(2);
        result.Value.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_state_Published_returns_only_chains_with_a_published_revision()
    {
        (var repo, var source) = BuildSource();
        FakeClock clock = new(FixedMoment);
        var draftOnly = Seed(repo, "Line-Draft", clock);
        var published = Seed(repo, "Line-Pub", clock);
        published.Publish(OverlayRevisionNumber.One, OperatorIdentifier.From(Guid.CreateVersion7()), clock);

        ListOverlaysQueryHandler handler = new(source);
        var result = await handler.HandleAsync(
            new ListOverlaysQuery(OverlayRevisionState.Published), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Chains.ShouldBeEmpty();
        result.Value.Published.Count.ShouldBe(1);
        result.Value.Published[0].Name.ShouldBe("Line-Pub");
        _ = draftOnly;
    }

    [Fact]
    public async Task With_state_Draft_returns_only_chains_with_a_draft_revision()
    {
        (var repo, var source) = BuildSource();
        FakeClock clock = new(FixedMoment);
        Seed(repo, "Line-Draft", clock);
        var published = Seed(repo, "Line-Pub", clock);
        published.Publish(OverlayRevisionNumber.One, OperatorIdentifier.From(Guid.CreateVersion7()), clock);

        ListOverlaysQueryHandler handler = new(source);
        var result = await handler.HandleAsync(
            new ListOverlaysQuery(OverlayRevisionState.Draft), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Chains.Select(dto => dto.Name).ShouldBe(["Line-Draft"]);
        result.Value.Published.ShouldBeEmpty();
    }
}
