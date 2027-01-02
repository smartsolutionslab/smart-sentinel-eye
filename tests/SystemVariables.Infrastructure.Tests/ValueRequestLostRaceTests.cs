using System.Globalization;
using JasperFx.CodeGeneration.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.SystemVariables.Application.Commands.Handlers;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using Wolverine;
using Variable = SmartSentinelEye.SystemVariables.Domain.Variable.Variable;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests;

/// <summary>ADR-0216. The reservation and the value share a transaction, so a lost save takes the reservation with it.</summary>
public class ValueRequestLostRaceTests
{
    private static readonly DateTimeOffset Moment = DateTimeOffset.Parse("2027-01-02T11:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_value_that_loses_to_another_write_is_set_by_the_next_attempt()
    {
        Script script = new(lostRaces: 1);

        await DeliverAsync(script);

        script.Repositories.Count.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Repositories.ShouldAllBe(repository => repository.Loads == 1);
        script.Repositories[^1].Loaded.ShouldNotBeNull().Value.ShouldBe(new VariableValue.NumberValue(50));
    }

    [Fact]
    public async Task A_value_that_loses_twice_is_not_tried_a_third_time()
    {
        Script script = new(lostRaces: 2);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => DeliverAsync(script));

        script.Repositories.Count.ShouldBe(2);
    }

    private static async Task DeliverAsync(Script script)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddSingleton(script)
            .AddSingleton<IClock, FixedClock>()
            .AddScoped<IVariableRepository, RacingRepository>()
            .AddScoped<IVariableValueRequestDedupStore, RacingDedupStore>()
            .AddScoped<SetVariableValueCommandHandler>()
            .AddScoped<SystemVariableValueRequestedV1Handler>();
        builder.UseWolverine(opts =>
        {
            opts.Discovery.IncludeAssembly(typeof(SystemVariableValueRequestedV1Handler).Assembly);
            opts.Policies.Add<ValueRequestFailurePolicy>();
            opts.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
            opts.StubAllExternalTransports();
        });
        using var host = builder.Build();
        await host.StartAsync();

        SystemVariableValueRequestedV1 message = new(
            "lineSpeed",
            "50",
            Moment,
            Guid.CreateVersion7(),
            new EventMetadata(Guid.CreateVersion7(), Moment, "munich", null),
            Guid.CreateVersion7());

        await host.Services.GetRequiredService<IMessageBus>().InvokeAsync(message);
    }

    public sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Moment;
    }

    public sealed class Script(int lostRaces)
    {
        public List<RacingRepository> Repositories { get; } = [];

        public bool LosesNext => Repositories.Count < lostRaces;
    }

    public sealed class RacingDedupStore : IVariableValueRequestDedupStore
    {
        public Task<bool> TryReserveAsync(
            FabIdentifier fab, string variableName, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> TryReserveAsync(
            FabIdentifier fab, string variableName, Guid rule, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    public sealed class RacingRepository : IVariableRepository
    {
        private readonly bool losesTheRace;

        public RacingRepository(Script script)
        {
            losesTheRace = script.LosesNext;
            script.Repositories.Add(this);
        }

        public int Loads { get; private set; }

        public Variable? Loaded { get; private set; }

        public Task<Option<Variable>> GetByNameAsync(FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
        {
            Loads++;
            Loaded = Variable.Define(
                fab,
                name,
                VariableType.Number,
                new VariableValue.NumberValue(5),
                booleanLabels: null,
                OperatorIdentifier.From(Guid.CreateVersion7()),
                new FixedClock());
            return Task.FromResult(Option<Variable>.Some(Loaded));
        }

        public Task SaveAsync(CancellationToken cancellationToken) =>
            losesTheRace ? throw new DbUpdateConcurrencyException("another writer saved first") : Task.CompletedTask;

        public Task<Option<Variable>> GetByIdentifierAsync(VariableIdentifier variable, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> ExistsIncludingArchivedAsync(FabIdentifier fab, VariableName name, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
            FabIdentifier fab, VariableName name, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Add(Variable variable) => throw new NotSupportedException();
    }
}
