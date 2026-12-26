using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

/// <summary>
/// A caller that defines variables can take them away again (#2004).
///
/// <para>
/// The audit-ingest measurement defines 51 variables per run and, against a
/// run-mode stack that is never torn down, kept every one of them: 1468 of the
/// 1559 rows on the dev stack were measurement residue. There is no delete
/// endpoint and that is deliberate — archiving is the removal the domain
/// offers — so what a run needs is a sweep that archives what it created.
/// </para>
///
/// <para>
/// <b>This covers the sweep, not the run's use of it.</b> Driving the real
/// measurement here would mean 1100 events and a three-minute wait for a
/// property that does not need them. What the measurement adds on top is one
/// call, and a run-mode run reports what it archived.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class VariableResidueCleanupTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetSystemVariablesAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_swept_variable_is_archived_and_gone_from_the_listing()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        string[] names = [UniqueName(), UniqueName(), UniqueName()];
        foreach (var name in names)
        {
            (await DefineAsync(variables, name)).EnsureSuccessStatusCode();
        }

        var archived = await VariableRequests.ArchiveAllAsync(variables, names, CancellationToken.None);

        archived.ShouldBe(names.Length);
        foreach (var name in names)
        {
            (await StateAsync(variables, name)).ShouldBe("Archived");
        }

        (await NamesAsync(variables)).ShouldNotContain(names[0]);
    }

    /// <summary>
    /// The sweep answers for every variable it was given, or its count is a
    /// number a caller cannot act on — "51 archived" from a run that left ten
    /// behind is worse than no figure at all.
    /// </summary>
    [Fact]
    public async Task A_variable_that_cannot_be_archived_fails_the_sweep_rather_than_shrinking_the_count()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var defined = UniqueName();
        (await DefineAsync(variables, defined)).EnsureSuccessStatusCode();

        await Should.ThrowAsync<HttpRequestException>(() =>
            VariableRequests.ArchiveAllAsync(
                variables, [defined, UniqueName()], CancellationToken.None));
    }

    private static Task<HttpResponseMessage> DefineAsync(HttpClient variables, string name) =>
        VariableRequests.DefineAsync(
            variables,
            new DefineVariableBodyBuilder()
                .WithName(name)
                .WithType("Number")
                .WithInitialValue("1")
                .WithTruthyLabel((string?)null)
                .WithFalsyLabel((string?)null)
                .Build(),
            "/system-variables",
            CancellationToken.None);

    // Reads the archived listing rather than by name (spec 239): this
    // sweep-test's subject is "the variable reached Archived", not "archived
    // variables are readable by name" — #2446's fix narrows GET /{name} to
    // non-Archived rows, so a by-name read can no longer answer for it.
    private static async Task<string?> StateAsync(HttpClient variables, string name)
    {
        var listed = await variables.GetAsync("/system-variables?state=Archived");
        listed.EnsureSuccessStatusCode();
        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return payload.EnumerateArray()
            .Where(row => row.GetProperty("name").GetString() == name)
            .ShouldHaveSingleItem()
            .GetProperty("state").GetString();
    }

    private static async Task<IReadOnlyList<string?>> NamesAsync(HttpClient variables)
    {
        var listed = await variables.GetAsync("/system-variables");
        listed.EnsureSuccessStatusCode();
        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return payload.EnumerateArray().Select(row => row.GetProperty("name").GetString()).ToArray();
    }

    private static string UniqueName() => $"res{Guid.NewGuid():N}"[..16];
}
