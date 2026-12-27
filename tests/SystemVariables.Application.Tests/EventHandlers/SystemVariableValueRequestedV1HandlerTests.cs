using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.SystemVariables.Application.Commands.Handlers;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Application.Tests.Fakes;
using SmartSentinelEye.SystemVariables.Domain.Tests.Variable.Builders;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Domain.Variable.Events;

namespace SmartSentinelEye.SystemVariables.Application.Tests.EventHandlers;

public class SystemVariableValueRequestedV1HandlerTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-05-28T08:14:33Z", CultureInfo.InvariantCulture);
    private static readonly EventMetadata TestMetadata = MetadataFor("munich");

    /// <summary>
    /// Spec 014 made the fab load-bearing: a request without one applies to
    /// nothing. These tests are about dedup and dispatch, so they carry a fab
    /// and the fab-specific cases name their own.
    /// </summary>
    private static EventMetadata MetadataFor(string fab) => MetadataFor(fab, rootIngestedAt: null);

    private static EventMetadata MetadataFor(string fab, DateTimeOffset? rootIngestedAt) => new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa"),
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture),
        fab,
        null,
        rootIngestedAt);

    /// <summary>
    /// When EventIngestion accepted the plant-floor event at the root of the
    /// request — the near end of §IV's <c>event → overlay state</c> leg.
    /// Deliberately earlier than <see cref="Moment"/>, so a handler that
    /// re-stamped the moment it acted instead of forwarding the one it was
    /// given would fail rather than coincide.
    /// </summary>
    private static readonly DateTimeOffset Accepted =
        DateTimeOffset.Parse("2026-05-28T08:14:32.250Z", CultureInfo.InvariantCulture);

    internal sealed class FakeDedupStore : IVariableValueRequestDedupStore
    {
        public HashSet<(string, string, Guid)> Reserved { get; } = [];

        public HashSet<(string, string, Guid, Guid)> ReservedByRule { get; } = [];

        // The fab is part of the key here exactly as in production. Keyed on
        // the pair alone, two fabs reacting to one ingested event would look
        // like a redelivery and the second fab's change would vanish — the bug
        // being fixed, reproduced inside the thing meant to detect it.
        public Task<bool> TryReserveAsync(
            FabIdentifier fab, string variableName, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
            Task.FromResult(Reserved.Add((fab.Value, variableName, causingEventIdentifier)));

        public Task<bool> TryReserveAsync(
            FabIdentifier fab,
            string variableName,
            Guid rule,
            Guid causingEventIdentifier,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(ReservedByRule.Add((fab.Value, variableName, rule, causingEventIdentifier)));
        }
    }

    private static SetVariableValueCommandHandler BuildSetHandler(InMemoryVariableRepository repo) =>
        new(repo, new FakeClock(Moment),
            NullLogger<SetVariableValueCommandHandler>.Instance);

    [Fact]
    public async Task First_delivery_dispatches_SetVariableValue_against_the_existing_handler()
    {
        InMemoryVariableRepository repo = new();
        var oeeLine1 = new VariableBuilder()
            .Named("oeeLine1").OfType(VariableType.Number).At(Moment).Build();
        repo.Add(oeeLine1);

        FakeDedupStore dedup = new();
        SystemVariableValueRequestedV1Handler handler = new(
            dedup, BuildSetHandler(repo),
            NullLogger<SystemVariableValueRequestedV1Handler>.Instance);

        await handler.Handle(
            new SystemVariableValueRequestedV1("oeeLine1", "82.5", Moment, Guid.CreateVersion7(), Metadata: TestMetadata),
            CancellationToken.None);

        oeeLine1.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(82.5);
    }

    [Fact]
    public async Task Second_delivery_with_the_same_causing_event_is_a_no_op()
    {
        InMemoryVariableRepository repo = new();
        var oeeLine1 = new VariableBuilder()
            .Named("oeeLine1").OfType(VariableType.Number).At(Moment).Build();
        repo.Add(oeeLine1);

        FakeDedupStore dedup = new();
        SystemVariableValueRequestedV1Handler handler = new(
            dedup, BuildSetHandler(repo),
            NullLogger<SystemVariableValueRequestedV1Handler>.Instance);

        var causing = Guid.CreateVersion7();
        await handler.Handle(
            new SystemVariableValueRequestedV1("oeeLine1", "82.5", Moment, causing, Metadata: TestMetadata),
            CancellationToken.None);
        await handler.Handle(
            new SystemVariableValueRequestedV1("oeeLine1", "999", Moment, causing, Metadata: TestMetadata),
            CancellationToken.None);

        // Second delivery's value (999) MUST NOT win.
        oeeLine1.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(82.5);
    }

    /// <summary>
    /// <b>The two halves of this test are not equally strong, and saying which
    /// is which is the point</b> (#2151, census detection 4).
    ///
    /// <para>
    /// <c>repo.Variables.ShouldBeEmpty()</c> is true by construction: the
    /// handler dispatches <c>SetVariableValueCommand</c>, and setting a value
    /// never calls <c>IVariableRepository.Add</c>. There is no create path to
    /// get wrong, so no double can make that line red — it is a
    /// <b>forward-looking regression guard</b> on a create path nobody has
    /// written, and the double is already able to catch one (the repository is
    /// the same seam <c>DefineVariableCommandHandler</c> creates through, and
    /// this fake records every <c>Add</c>). It stays for that reason, not
    /// because it proves anything today.
    /// </para>
    ///
    /// <para>
    /// The half that <i>can</i> fail is the logging, and it was previously
    /// unasserted: the handler was handed a <c>NullLogger</c>, so the "is
    /// logged" in this test's own name was carried by nothing at all. A drop
    /// that says nothing — or that says something without naming the value that
    /// failed — is indistinguishable from automation quietly having stopped,
    /// which is the failure mode this file's neighbours were written for.
    /// </para>
    /// </summary>
    [Fact]
    public async Task Invalid_variable_name_is_logged_and_dropped()
    {
        InMemoryVariableRepository repo = new();
        FakeDedupStore dedup = new();
        CapturingLogger<SystemVariableValueRequestedV1Handler> logger = new();
        SystemVariableValueRequestedV1Handler handler = new(
            dedup, BuildSetHandler(repo), logger);

        // The handler should not throw; it logs + returns.
        await handler.Handle(
            new SystemVariableValueRequestedV1("1bad", "1", Moment, Guid.CreateVersion7(), Metadata: TestMetadata),
            CancellationToken.None);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldContain(
            "1bad",
            customMessage: "the rejected name is the only thing that tells the Automation "
            + "team which rule authored it; a line without it sends nobody anywhere");

        repo.Variables.ShouldBeEmpty(
            "a value request must never bring a variable into existence — the create path "
            + "is DefineVariable's alone. Vacuous today (see the remarks): kept as the guard "
            + "on the day someone adds one");
    }

    // ---- spec 014 T020: the downstream effect, not merely "nothing threw" ----

    [Fact]
    public async Task A_munich_request_changes_munichs_variable_and_leaves_dresdens_alone()
    {
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);
        var dresden = Seed(repo, "dresden", 2);

        var handler = BuildHandler(repo);

        await handler.Handle(
            new SystemVariableValueRequestedV1(
                "oeeLine1", "82.5", Moment, Guid.CreateVersion7(), MetadataFor("munich")),
            CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(82.5);
        // The assertion that matters: a still-global write would have hit
        // whichever row the name matched, and passing on munich alone would
        // not notice.
        dresden.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(2);
    }

    [Fact]
    public async Task A_request_carrying_no_fab_changes_nothing()
    {
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);

        var handler = BuildHandler(repo);

        await handler.Handle(
            new SystemVariableValueRequestedV1(
                "oeeLine1", "82.5", Moment, Guid.CreateVersion7(), MetadataFor(null!)),
            CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(1);
    }

    [Fact]
    public async Task A_request_naming_another_fabs_variable_changes_nothing()
    {
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);

        var handler = BuildHandler(repo);

        // dresden holds no oeeLine1; munich's must not stand in for it.
        await handler.Handle(
            new SystemVariableValueRequestedV1(
                "oeeLine1", "82.5", Moment, Guid.CreateVersion7(), MetadataFor("dresden")),
            CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(1);
    }

    [Fact]
    public async Task Two_fabs_reacting_to_one_ingested_event_both_apply()
    {
        // The dedup key includes the fab, so a shared causing event identifier
        // is not a redelivery. Without this the second fab's legitimate change
        // is swallowed — the normal case once both fabs run rules on one
        // trigger, not an edge one.
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);
        var dresden = Seed(repo, "dresden", 2);

        var handler = BuildHandler(repo);
        var causing = Guid.CreateVersion7();

        await handler.Handle(
            new SystemVariableValueRequestedV1("oeeLine1", "10", Moment, causing, MetadataFor("munich")),
            CancellationToken.None);
        await handler.Handle(
            new SystemVariableValueRequestedV1("oeeLine1", "20", Moment, causing, MetadataFor("dresden")),
            CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(10);
        dresden.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(20);
    }

    // ---- spec 014 T021: the miss is diagnosable, not merely harmless ----

    [Fact]
    public async Task A_cross_fab_miss_is_logged_with_both_the_fab_and_the_name()
    {
        InMemoryVariableRepository repo = new();
        Seed(repo, "munich", 1);

        CapturingLogger<SystemVariableValueRequestedV1Handler> logger = new();
        SystemVariableValueRequestedV1Handler handler = new(
            new FakeDedupStore(), BuildSetHandler(repo), logger);

        await handler.Handle(
            new SystemVariableValueRequestedV1(
                "oeeLine1", "82.5", Moment, Guid.CreateVersion7(), MetadataFor("dresden")),
            CancellationToken.None);

        // The handler fails closed either way, so "nothing changed" cannot
        // tell this from a typo. Both identifiers must be present or the
        // operator cannot tell which fab was missing what.
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldContain("dresden");
        entry.Message.ShouldContain("oeeLine1");
    }

    [Fact]
    public async Task A_missing_fab_is_not_logged_as_a_malformed_name()
    {
        // #1252 hid for a release behind a shared message. These two drops have
        // different causes and different fixes, so they must not read alike.
        InMemoryVariableRepository repo = new();
        Seed(repo, "munich", 1);

        CapturingLogger<SystemVariableValueRequestedV1Handler> noFab = new();
        await new SystemVariableValueRequestedV1Handler(new FakeDedupStore(), BuildSetHandler(repo), noFab)
            .Handle(
                new SystemVariableValueRequestedV1(
                    "oeeLine1", "1", Moment, Guid.CreateVersion7(), MetadataFor(null!)),
                CancellationToken.None);

        CapturingLogger<SystemVariableValueRequestedV1Handler> badName = new();
        await new SystemVariableValueRequestedV1Handler(new FakeDedupStore(), BuildSetHandler(repo), badName)
            .Handle(
                new SystemVariableValueRequestedV1(
                    "1bad", "1", Moment, Guid.CreateVersion7(), TestMetadata),
                CancellationToken.None);

        noFab.Entries.ShouldHaveSingleItem().Message
            .ShouldNotBe(badName.Entries.ShouldHaveSingleItem().Message);
    }

    // ---- the dedup key names the rule ----

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // Built from the wire shape, so the test crosses the JSON join the rule travels over.
    private static SystemVariableValueRequestedV1 FromWire(
        string name, string value, Guid causing, Guid rule, EventMetadata metadata) =>
        JsonSerializer.Deserialize<SystemVariableValueRequestedV1>(
            JsonSerializer.Serialize(
                new
                {
                    name,
                    value,
                    requestedAt = Moment,
                    causingEventIdentifier = causing,
                    metadata,
                    rule,
                },
                Web),
            Web)!;

    [Fact]
    public async Task Two_rules_setting_one_variable_from_one_event_both_apply_and_the_second_value_stays()
    {
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);
        FakeDedupStore dedup = new();
        SystemVariableValueRequestedV1Handler handler = new(
            dedup, BuildSetHandler(repo),
            NullLogger<SystemVariableValueRequestedV1Handler>.Instance);
        var causing = Guid.CreateVersion7();
        var ruleA = Guid.CreateVersion7();
        var ruleB = Guid.CreateVersion7();

        await handler.Handle(
            FromWire("oeeLine1", "50", causing, ruleA, MetadataFor("munich")), CancellationToken.None);
        await handler.Handle(
            FromWire("oeeLine1", "75", causing, ruleB, MetadataFor("munich")), CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(75);
        dedup.ReservedByRule.Count.ShouldBe(2);
        dedup.ReservedByRule.ShouldBe(
            [("munich", "oeeLine1", ruleA, causing), ("munich", "oeeLine1", ruleB, causing)],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_redelivery_of_one_rules_request_is_a_no_op_even_under_a_new_message_identifier()
    {
        InMemoryVariableRepository repo = new();
        var munich = Seed(repo, "munich", 1);
        var handler = BuildHandler(repo);
        var causing = Guid.CreateVersion7();
        var rule = Guid.CreateVersion7();

        await handler.Handle(
            FromWire("oeeLine1", "82.5", causing, rule, MetadataWithIdentifier(Guid.CreateVersion7())),
            CancellationToken.None);
        await handler.Handle(
            FromWire("oeeLine1", "999", causing, rule, MetadataWithIdentifier(Guid.CreateVersion7())),
            CancellationToken.None);

        munich.Value.ShouldBeOfType<VariableValue.NumberValue>().Value.ShouldBe(82.5);
    }

    private static EventMetadata MetadataWithIdentifier(Guid eventIdentifier) => new(
        eventIdentifier,
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture),
        "munich",
        null,
        null);

    private static Variable Seed(InMemoryVariableRepository repo, string fab, double value)
    {
        var variable = new VariableBuilder()
            .WithFab(fab)
            .Named("oeeLine1")
            .OfType(VariableType.Number)
            .WithInitialValue(new VariableValue.NumberValue(value))
            .At(Moment)
            .Build();
        variable.ClearPendingEvents();
        repo.Add(variable);

        return variable;
    }

    /// <summary>
    /// Spec 133 SC-002. The leg's near end has to reach the far end, and the
    /// far end is in another context: LayoutComposition pushes the resolved
    /// label. Everything between — the command, the aggregate, the domain
    /// event, the integration event — is only a carrier, and before #2173 it
    /// dropped its cargo at the value write. Nothing downstream could then time
    /// the leg, so SystemVariables timed a prefix of it under the leg's name.
    ///
    /// <para>
    /// Run as one chain rather than four unit hops on purpose: each hop
    /// individually forwarding a field proves nothing if any one of them mints
    /// fresh metadata, which is exactly what <c>EventMetadata</c>'s own
    /// documentation warns about.
    /// </para>
    /// </summary>
    [Fact]
    public async Task The_acceptance_moment_reaches_the_event_that_pushes_the_overlay()
    {
        InMemoryVariableRepository repo = new();
        Seed(repo, "munich", 1);

        var overlay = Guid.CreateVersion7();
        InMemoryReverseIndex index = new();
        index.TryUpsertOverlayReferences(overlay, 1, ["OEE: {{oeeLine1}}%"]);

        FakeEventBus bus = new();
        VariableValueChangedDomainEventHandler resolution = new(
            bus, index, new FakeOverlayTextVersions(), repo, new Resolver(),
            NullLogger<VariableValueChangedDomainEventHandler>.Instance);
        repo.OnDomainEvent = (domainEvent, token) => domainEvent is VariableValueChangedDomainEvent changed
            ? resolution.Handle(changed, token)
            : Task.CompletedTask;

        SystemVariableValueRequestedV1Handler handler = new(
            new FakeDedupStore(), BuildSetHandler(repo),
            NullLogger<SystemVariableValueRequestedV1Handler>.Instance);

        await handler.Handle(
            new SystemVariableValueRequestedV1(
                "oeeLine1", "82.5", Moment, Guid.CreateVersion7(), MetadataFor("munich", Accepted)),
            CancellationToken.None);

        var push = bus.Published
            .OfType<ResolvedOverlayTextChangedV3>()
            .ShouldHaveSingleItem();
        push.Overlay.ShouldBe(overlay);
        push.Metadata.RootIngestedAt.ShouldBe(
            Accepted,
            "the push is where this leg ends, so the moment it started has to arrive with it");
    }

    private static SystemVariableValueRequestedV1Handler BuildHandler(InMemoryVariableRepository repo) =>
        new(new FakeDedupStore(), BuildSetHandler(repo),
            NullLogger<SystemVariableValueRequestedV1Handler>.Instance);
}
