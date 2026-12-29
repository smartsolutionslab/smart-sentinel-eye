using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

/// <summary>
/// First integration coverage for SystemVariables. Every other context had a
/// suite; this one had none, and none of its endpoints were exercised
/// end-to-end by anything except a gateway routing assertion.
///
/// <para>
/// That matters for spec 012: <c>PUT /{name}/value</c> is the cleanest
/// lost-update in the system — two operators set the same variable and the
/// last write wins, with no revision history to make the loss visible
/// afterwards. This establishes the baseline before the concurrency
/// behaviour lands on top of it, so a regression there is attributable.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class SystemVariableLifecycleIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetSystemVariablesAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_defined_variable_is_readable_by_name()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();

        var defined = await DefineNumberAsync(variables, name, "41");
        defined.StatusCode.ShouldBe(HttpStatusCode.Created);

        var fetched = await variables.GetAsync($"/system-variables/{name}");
        fetched.EnsureSuccessStatusCode();

        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        payload.GetProperty("name").GetString().ShouldBe(name);
        payload.GetProperty("type").GetString().ShouldBe("Number");
        payload.GetProperty("value").GetString().ShouldBe("41");
        payload.GetProperty("state").GetString().ShouldBe("Defined");
    }

    [Fact]
    public async Task Setting_a_value_replaces_the_previous_one()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var updated = await VariableRequests.SetValueAsync(variables, name, "99");
        updated.EnsureSuccessStatusCode();

        var payload = await ReadAsync(variables, name);
        payload.GetProperty("value").GetString().ShouldBe("99");
    }

    [Fact]
    public async Task A_duplicate_name_is_refused_with_409()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var duplicate = await DefineNumberAsync(variables, name, "2");

        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_value_that_does_not_match_the_declared_type_is_refused_with_400()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var refused = await VariableRequests.SetValueAsync(variables, name, "not-a-number");

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Reads the archived listing rather than by name (spec 239): this test's
    // subject is "the variable reached Archived", not "archived variables are
    // readable by name" — the by-name read here was test convenience, not a
    // decision (no production reader relies on it), and #2446's fix narrows
    // GET /{name} to non-Archived rows.
    [Fact]
    public async Task Archiving_moves_the_variable_out_of_Active()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var archived = await VariableRequests.ArchiveAsync(variables, name);
        archived.EnsureSuccessStatusCode();

        var row = (await ArchivedRowsNamedAsync(variables, name)).ShouldHaveSingleItem();
        row.GetProperty("state").GetString().ShouldBe("Archived");
    }

    // #2446: GetVariableQueryHandler didn't exclude Archived the way
    // VariableRepository.GetByNameAsync already does, so re-defining an
    // archived name in the same fab reads as a false cross-fab ambiguity
    // instead of resolving to the live variable, and the caller can never
    // reach the ETag/If-Match round trip that follows.
    [Fact]
    public async Task A_name_freed_by_archiving_is_readable_and_writable_again()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();

        (await DefineNumberAsync(variables, name, "1")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await VariableRequests.ArchiveAsync(variables, name)).EnsureSuccessStatusCode();

        // Arrange, not the defect under test: FR-005 says this must succeed.
        var redefined = await DefineNumberAsync(variables, name, "2");
        redefined.StatusCode.ShouldBe(
            HttpStatusCode.Created,
            $"defining '{name}' again after archiving it must succeed (FR-005); "
                + $"this is the test's arrangement, not the defect under test: "
                + $"{await redefined.Content.ReadAsStringAsync()}");

        // By hand, not VariableRequests.VersionAsync, which hides the status
        // behind EnsureSuccessStatusCode.
        var fetched = await variables.GetAsync($"/system-variables/{name}");
        var fetchedBody = await fetched.Content.ReadAsStringAsync();
        fetched.StatusCode.ShouldBe(HttpStatusCode.OK, fetchedBody);

        var payload = JsonSerializer.Deserialize<JsonElement>(fetchedBody);
        payload.GetProperty("state").GetString().ShouldBe("Defined");
        payload.GetProperty("value").GetString().ShouldBe("2");
        var version = payload.GetProperty("version").GetInt32();
        fetched.Headers.ETag?.Tag.ShouldBe($"\"{version}\"");

        var write = VariableRequests.Conditional(HttpMethod.Put, name, "value", version);
        write.Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue("3").Build());
        var updated = await variables.SendAsync(write);
        updated.EnsureSuccessStatusCode();

        (await ReadAsync(variables, name)).GetProperty("value").GetString().ShouldBe("3");
    }

    [Fact]
    public async Task Setting_with_the_version_of_an_archived_variable_leaves_the_one_defined_after_it_alone()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();
        var seen = await VariableRequests.VersionAsync(variables, name);
        (await VariableRequests.ArchiveAsync(variables, name)).EnsureSuccessStatusCode();
        (await DefineNumberAsync(variables, name, "2")).EnsureSuccessStatusCode();

        var write = VariableRequests.Conditional(HttpMethod.Put, name, "value", seen);
        write.Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue("999").Build());
        var refused = await variables.SendAsync(write);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict, await refused.Content.ReadAsStringAsync());
        (await ReadAsync(variables, name)).GetProperty("value").GetString().ShouldBe("2");
    }

    // #2200: SetVariableValueCommandHandler's now-deleted Archived check could
    // never be reached — GetByNameAsync already excludes Archived rows, so the
    // lookup answers not-found first (FR-005; the name is free for re-use).
    [Fact]
    public async Task Setting_a_value_on_an_archived_variable_is_refused_as_not_found()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();
        var version = await VariableRequests.VersionAsync(variables, name);
        (await VariableRequests.ArchiveAsync(variables, name)).EnsureSuccessStatusCode();

        var write = VariableRequests.Conditional(HttpMethod.Put, name, "value", version);
        write.Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue("2").Build());
        var refused = await variables.SendAsync(write);

        refused.StatusCode.ShouldBe(
            HttpStatusCode.NotFound,
            $"setting a value on archived variable '{name}' must read as not-found (FR-005), not a "
                + $"conflict: {await refused.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task An_unknown_variable_reads_as_404()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");

        var fetched = await variables.GetAsync($"/system-variables/{UniqueName()}");

        fetched.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_list_endpoint_returns_a_defined_variable()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "7")).EnsureSuccessStatusCode();

        var listed = await variables.GetAsync("/system-variables");
        listed.EnsureSuccessStatusCode();

        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();
        payload.EnumerateArray()
            .Select(row => row.GetProperty("name").GetString())
            .ShouldContain(name);
    }

    // #2015. The point of archiving: the row leaves the listing an operator
    // sees by default, and comes back only when they ask. Also pins the
    // endpoint's contract — includeArchived has to stay optional, because the
    // request this test makes carries no query string at all.
    [Fact]
    public async Task An_archived_variable_leaves_the_default_listing()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();
        (await VariableRequests.ArchiveAsync(variables, name)).EnsureSuccessStatusCode();

        (await NamesAsync(variables, "/system-variables")).ShouldNotContain(name);
        (await NamesAsync(variables, "/system-variables?includeArchived=true")).ShouldContain(name);
        (await NamesAsync(variables, "/system-variables?state=Archived")).ShouldContain(name);
    }

    [Fact]
    public async Task A_mutation_without_If_Match_is_refused_with_428()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var refused = await variables.PutAsJsonAsync(
            $"/system-variables/{name}/value",
            new SetVariableValueBodyBuilder().WithValue("2").Build());

        refused.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
    }

    // The lost update this whole spec is aimed at, on the one aggregate with
    // no revision history to make it visible after the fact.
    [Fact]
    public async Task A_second_writer_holding_the_old_version_is_refused_with_409()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        var bothRead = await VariableRequests.VersionAsync(variables, name);

        var first = await VariableRequests.SetValueAsync(variables, name, "10");
        first.EnsureSuccessStatusCode();

        var second = VariableRequests.Conditional(HttpMethod.Put, name, "value", bothRead);
        second.Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue("20").Build());
        var refused = await variables.SendAsync(second);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("VARIABLE_STALE");

        // The first writer's value survives — that is the whole point.
        var stored = await ReadAsync(variables, name);
        stored.GetProperty("value").GetString().ShouldBe("10");
    }

    [Fact]
    public async Task The_same_write_succeeds_once_the_caller_re_reads()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = UniqueName();
        (await DefineNumberAsync(variables, name, "1")).EnsureSuccessStatusCode();

        (await VariableRequests.SetValueAsync(variables, name, "10")).EnsureSuccessStatusCode();
        var retried = await VariableRequests.SetValueAsync(variables, name, "20");

        retried.EnsureSuccessStatusCode();
        (await ReadAsync(variables, name)).GetProperty("value").GetString().ShouldBe("20");
    }

    private static Task<HttpResponseMessage> DefineNumberAsync(HttpClient variables, string name, string initial) =>
        VariableRequests.DefineAsync(
            variables,
            new DefineVariableBodyBuilder()
                .WithName(name)
                .WithType("Number")
                .WithInitialValue(initial)
                .WithTruthyLabel((string?)null)
                .WithFalsyLabel((string?)null)
                .Build(),
            "/system-variables",
            CancellationToken.None);

    private static async Task<IReadOnlyList<string?>> NamesAsync(HttpClient variables, string url)
    {
        var listed = await variables.GetAsync(url);
        listed.EnsureSuccessStatusCode();

        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return payload.EnumerateArray().Select(row => row.GetProperty("name").GetString()).ToArray();
    }

    private static async Task<JsonElement> ReadAsync(HttpClient variables, string name)
    {
        var fetched = await variables.GetAsync($"/system-variables/{name}");
        fetched.EnsureSuccessStatusCode();

        return await fetched.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<IReadOnlyList<JsonElement>> ArchivedRowsNamedAsync(HttpClient variables, string name)
    {
        var listed = await variables.GetAsync("/system-variables?state=Archived");
        listed.EnsureSuccessStatusCode();
        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return payload.EnumerateArray().Where(row => row.GetProperty("name").GetString() == name).ToArray();
    }

    // Variable names are unique across the context and the fixture is shared,
    // so each test mints its own rather than relying on reset ordering.
    private static string UniqueName() => $"var{Guid.NewGuid():N}"[..16];
}
