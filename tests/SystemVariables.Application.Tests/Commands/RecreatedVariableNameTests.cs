using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Commands;
using SmartSentinelEye.SystemVariables.Application.Commands.Handlers;
using SmartSentinelEye.SystemVariables.Application.Tests.Fakes;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Tests.Commands;

/// <summary>
/// Changing a variable's type means archiving it and defining it again under the same name.
/// A page that still shows the old variable must not act on the new one.
/// </summary>
public class RecreatedVariableNameTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");
    private static readonly VariableName LeakRate = VariableName.From("leakRate");
    private static readonly OperatorIdentifier Editor = OperatorIdentifier.From(Guid.CreateVersion7());

    private readonly InMemoryVariableRepository variables = new();
    private readonly FakeClock clock = new(DateTimeOffset.Parse("2026-05-28T08:00:00Z", CultureInfo.InvariantCulture));

    [Fact]
    public async Task Setting_the_old_variable_does_not_set_the_one_defined_after_it()
    {
        var seen = await DefineAsync();
        await ArchiveAsync(seen);
        await DefineAsync();

        SetVariableValueCommandHandler set = new(variables, clock, NullLogger<SetVariableValueCommandHandler>.Instance);
        var result = await set.HandleAsync(
            new SetVariableValueCommand(Munich, LeakRate, "999", Editor, Option<int>.Some(seen), Option<DateTimeOffset>.None),
            CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("VARIABLE_STALE");
        variables.Variables[^1].Value.ShouldBe(VariableValue.Unset.Instance);
    }

    [Fact]
    public async Task Archiving_the_old_variable_does_not_archive_the_one_defined_after_it()
    {
        var seen = await DefineAsync();
        await ArchiveAsync(seen);
        await DefineAsync();

        var result = await ArchiveAsync(seen);

        result.IsFailure.ShouldBeTrue();
        variables.Variables[^1].State.ShouldNotBe(VariableState.Archived);
    }

    private async Task<int> DefineAsync()
    {
        DefineVariableCommandHandler define = new(variables, clock, NullLogger<DefineVariableCommandHandler>.Instance);
        DefineVariableCommand defineVariableCommand = new(Munich, LeakRate, VariableType.Number, null, null, Editor);

        (await define.HandleAsync(defineVariableCommand, CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return variables.Variables[^1].Version;
    }

    private Task<Result<VariableIdentifier, ArchiveVariableError>> ArchiveAsync(int expectedVersion)
    {
        ArchiveVariableCommandHandler archive = new(variables, clock, NullLogger<ArchiveVariableCommandHandler>.Instance);
        return archive.HandleAsync(new ArchiveVariableCommand(Munich, LeakRate, Editor, expectedVersion), CancellationToken.None);
    }
}
