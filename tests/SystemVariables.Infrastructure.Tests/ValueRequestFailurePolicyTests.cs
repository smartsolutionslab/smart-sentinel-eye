using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests;

public class ValueRequestFailurePolicyTests
{
    [Fact]
    public async Task A_failed_value_request_is_dead_lettered_on_its_first_attempt_so_it_never_lands_behind_a_later_one()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<SystemVariableValueRequestedV1>().ShouldNotBeNull();
        InvalidOperationException failure = new("a transient failure");
        Envelope envelope = new(ARequest()) { Attempts = 1 };

        var rule = chain.Failures.ShouldHaveSingleItem();

        rule.Match.Matches(failure).ShouldBeTrue("any failure, not only the ones known today");
        rule.TryCreateContinuation(failure, envelope, out var continuation).ShouldBeTrue();
        continuation.ShouldNotBeNull().GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Theory]
    [MemberData(nameof(DuplicateDeliveries))]
    public async Task A_message_delivered_twice_is_left_to_wolverines_own_rule_which_discards_it(Exception duplicate)
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<SystemVariableValueRequestedV1>().ShouldNotBeNull();

        chain.Failures.ShouldHaveSingleItem().Match.Matches(duplicate).ShouldBeFalse(
            "dead-lettered, an already applied request would raise a false alert");
    }

    [Fact]
    public void The_module_registers_the_policy()
    {
        var module = Path.Combine(
            RepositoryRoot(), "src", "SystemVariables", "Infrastructure", "SystemVariablesInfrastructureModule.cs");

        File.ReadAllText(module).ShouldContain(
            "configureMore: opts => opts.Policies.Add<ValueRequestFailurePolicy>()",
            Case.Sensitive,
            "the tests above add the policy to their own host, so only this one notices the module dropping it");
    }

    public static TheoryData<Exception> DuplicateDeliveries() =>
    [
        new DuplicateIncomingEnvelopeException(new Envelope()),
        new PostgresException(
            "duplicate key value violates unique constraint",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.UniqueViolation,
            tableName: "wolverine_incoming_envelopes",
            constraintName: "pkey_wolverine_incoming_envelopes_id"),
    ];

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartSentinelEye.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public async Task No_other_chain_gains_a_failure_rule()
    {
        var graph = await DiscoverAsync();

        HandlerChain[] others = [.. graph.AllChains()
            .Where(chain => chain.MessageType != typeof(SystemVariableValueRequestedV1))];

        others.ShouldNotBeEmpty();
        others.ShouldAllBe(chain => !chain.Failures.Any());
    }

    private static async Task<HandlerGraph> DiscoverAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.UseWolverine(opts =>
        {
            opts.Discovery.IncludeAssembly(typeof(SystemVariableValueRequestedV1Handler).Assembly);
            opts.Policies.Add<ValueRequestFailurePolicy>();
            opts.StubAllExternalTransports();
        });

        using var host = builder.Build();
        await host.StartAsync();
        var graph = host.Services.GetRequiredService<HandlerGraph>();
        await host.StopAsync();
        return graph;
    }

    private static SystemVariableValueRequestedV1 ARequest() => new(
        "lineSpeed",
        "50",
        DateTimeOffset.UtcNow,
        Guid.CreateVersion7(),
        new EventMetadata(Guid.CreateVersion7(), DateTimeOffset.UtcNow, "munich", null));
}
