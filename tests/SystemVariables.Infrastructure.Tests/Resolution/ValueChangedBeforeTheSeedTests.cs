using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Domain.Variable.Events;
using SmartSentinelEye.SystemVariables.Infrastructure.Resolution;
using SmartSentinelEye.SystemVariables.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Resolution;

public class ValueChangedBeforeTheSeedTests
{
    private const string Munich = "munich";

    private static readonly Guid Overlay = Guid.CreateVersion7();
    private static readonly DateTimeOffset ChangedAt = new(2026, 10, 27, 8, 0, 0, TimeSpan.Zero);

    private static readonly string Listing =
        "{\"published\":[{\"overlayIdentifier\":\"" + Overlay + "\",\"revisionNumber\":3,"
        + "\"elements\":[{\"kind\":\"Text\",\"text\":\"OEE {{oeeLine1}} of {{target}}\"}]}]}";

    private readonly InMemoryReverseIndex index = new();
    private readonly RecordingCatchUp catchUp = new();

    [Fact]
    public async Task A_value_changed_before_the_index_is_seeded_reaches_the_wall_once_it_is()
    {
        var harness = await StartWithAFailedFirstAttemptAsync();

        await ChangeValueAsync(Munich, "oeeLine1");
        await SeedAsync(harness);
        await PassCommitGraceAsync(harness);

        await CaughtUpAsync(harness);
        catchUp.Pushed.ShouldBe([(Overlay, Munich)], "walls that stayed connected keep the old value otherwise");
    }

    [Fact]
    public async Task A_variable_archived_before_the_index_is_seeded_reaches_the_wall_once_it_is()
    {
        var harness = await StartWithAFailedFirstAttemptAsync();

        await ArchiveAsync(Munich, "oeeLine1");
        await SeedAsync(harness);
        await PassCommitGraceAsync(harness);

        await CaughtUpAsync(harness);
        catchUp.Pushed.ShouldBe([(Overlay, Munich)]);
    }

    [Fact]
    public async Task Two_variables_of_one_overlay_are_pushed_together_but_each_fab_on_its_own()
    {
        var harness = await StartWithAFailedFirstAttemptAsync();

        await ChangeValueAsync(Munich, "oeeLine1");
        await ChangeValueAsync(Munich, "target");
        await ChangeValueAsync("dresden", "target");
        await SeedAsync(harness);
        await PassCommitGraceAsync(harness);

        await CaughtUpAsync(harness);
        catchUp.Pushed.ShouldBe([(Overlay, Munich), (Overlay, "dresden")], ignoreOrder: true);
    }

    [Fact]
    public async Task A_push_that_fails_is_tried_again()
    {
        catchUp.FailuresLeft = 1;
        var harness = await StartWithAFailedFirstAttemptAsync();

        await ChangeValueAsync(Munich, "oeeLine1");
        await SeedAsync(harness);
        await PassCommitGraceAsync(harness);
        (await harness.WaitForLogAsync(message => message.Contains("Retrying in", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(2));

        await CaughtUpAsync(harness);
        catchUp.Pushed.ShouldBe([(Overlay, Munich)]);
    }

    [Fact]
    public async Task A_change_after_the_seed_leaves_nothing_to_catch_up()
    {
        var harness = await StartWithAFailedFirstAttemptAsync();
        await SeedAsync(harness);
        await harness.StopAsync();

        await ChangeValueAsync(Munich, "oeeLine1");

        index.CompleteSeed().ShouldBeEmpty();
        catchUp.Pushed.ShouldBeEmpty();
    }

    private async Task<SeederHarness> StartWithAFailedFirstAttemptAsync()
    {
        var harness = SeederHarness.Create(
            new(
                ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable),
                ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, Listing)),
            index,
            catchUp);
        await harness.StartAsync();
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        return harness;
    }

    private static async Task SeedAsync(SeederHarness harness)
    {
        harness.Clock.Advance(TimeSpan.FromSeconds(2));
        (await harness.WaitForLogAsync(message => message.StartsWith("ReverseIndex seeded", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
    }

    private static async Task PassCommitGraceAsync(SeederHarness harness)
    {
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
    }

    private static async Task CaughtUpAsync(SeederHarness harness)
    {
        (await harness.WaitForLogAsync(message => message.StartsWith("Pushed ", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();
    }

    private Task ChangeValueAsync(string fab, string name) =>
        new VariableValueChangedDomainEventHandler(
            new SilentBus(), index, new FirstVersion(), new NoVariables(), new Resolver(),
            NullLogger<VariableValueChangedDomainEventHandler>.Instance)
            .Handle(
                new VariableValueChangedDomainEvent(
                    VariableIdentifier.New(),
                    FabIdentifier.From(fab),
                    VariableName.From(name),
                    VariableType.String,
                    new VariableValue.StringValue("82.5"),
                    ChangedAt,
                    OperatorIdentifier.From(Guid.CreateVersion7()),
                    BooleanLabels: null,
                    Option<DateTimeOffset>.None),
                CancellationToken.None);

    private Task ArchiveAsync(string fab, string name) =>
        new VariableArchivedDomainEventHandler(
            new SilentBus(), index, new FirstVersion(), new NoVariables(), new Resolver(),
            NullLogger<VariableArchivedDomainEventHandler>.Instance)
            .Handle(
                new VariableArchivedDomainEvent(
                    VariableIdentifier.New(),
                    FabIdentifier.From(fab),
                    VariableName.From(name),
                    ChangedAt,
                    OperatorIdentifier.From(Guid.CreateVersion7())),
                CancellationToken.None);

    private sealed class RecordingCatchUp : IOverlayTextCatchUp
    {
        public int FailuresLeft { get; set; }

        public List<(Guid Overlay, string Fab)> Pushed { get; } = [];

        public Task PushAsync(Guid overlay, UnpushedChange change, CancellationToken cancellationToken)
        {
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new InvalidOperationException("the database is away");
            }

            Pushed.Add((overlay, change.Fab.Value));
            return Task.CompletedTask;
        }
    }

    private sealed class SilentBus : IEventBus
    {
        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : notnull => Task.CompletedTask;
    }

    private sealed class FirstVersion : IOverlayTextVersions
    {
        public Task<IReadOnlyDictionary<Guid, long>> AdvanceAsync(
            IReadOnlyCollection<Guid> overlayIdentifiers, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, long>>(overlayIdentifiers.ToDictionary(overlay => overlay, _ => 1L));

        public Task<long> CurrentAsync(Guid overlayIdentifier, CancellationToken cancellationToken) => Task.FromResult(1L);
    }

    private sealed class NoVariables : IVariableRepository
    {
        public Task<Option<Variable>> GetByIdentifierAsync(VariableIdentifier variable, CancellationToken cancellationToken) =>
            Task.FromResult(Option<Variable>.None);

        public Task<Option<Variable>> GetByNameAsync(
            FabIdentifier fab, VariableName name, CancellationToken cancellationToken) =>
            Task.FromResult(Option<Variable>.None);

        public Task<bool> ExistsIncludingArchivedAsync(
            FabIdentifier fab, VariableName name, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
            FabIdentifier fab, VariableName name, CancellationToken cancellationToken) =>
            Task.FromResult(Option<AggregateVersion>.None);

        public void Add(Variable variable)
        {
        }

        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
