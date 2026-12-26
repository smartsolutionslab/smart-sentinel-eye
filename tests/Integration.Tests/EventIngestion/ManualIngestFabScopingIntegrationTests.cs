using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Spec 018 T008 — SC-003, the manipulation path closed.
///
/// <para>
/// Before this feature a Dresden operator could <c>POST
/// /events/manual?fabId=munich</c> and get <b>201 Created</b>: the event was
/// filed against Munich, where it drives Munich's automation rules and changes
/// what Munich's operators see. It is the only path in the product by which
/// one fab alters another's state, and it is what these cases close.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class ManualIngestFabScopingIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string DresdenOperator = "op-dresden@dresden.test";
    private const string DresdenOperatorPassword = SeededCredentials.OpDresden;
    private const string MultiFabOperator = "op-multi@smart-sentinel-eye.test";
    private const string MultiFabOperatorPassword = SeededCredentials.OpMulti;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// The inference, checked where it lands rather than by its status code.
    ///
    /// <para>
    /// <b>201 is not the assertion.</b> The inferred branch of
    /// <c>FabResolution.ResolveForWriteAsync</c> never calls
    /// <c>EnsureAccessAsync</c> — it has nothing to check, having derived the
    /// fab from the caller's own single group — so an inference that fell back
    /// to the <c>munich</c> default would return 201 just the same and this
    /// case would pass while the regression it exists to catch went through.
    /// The event has to be read back out of dresden.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_single_fab_operator_has_dresden_inferred_not_the_default()
    {
        // Run-unique: a fixed literal cannot tell this run's event from one a
        // previous run left in the same database.
        var kind = $"Inferred{Guid.NewGuid():N}"[..24];

        using var events = await ClientFor(DresdenOperator);

        var created = await events.PostAsJsonAsync("/events/manual", Body(kind));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        using var reader = await ClientFor(MultiFabOperator);
        (await WaitForCountAsync(reader, "dresden", kind)).ShouldBe(
            1, "the inferred fab did not land in dresden");

        // And not in munich, which is what everything else in the system
        // defaults to. Checked without waiting: the event has already been seen
        // to land, so if it had gone to munich instead it would be there now.
        (await CountAsync(reader, "munich", kind)).ShouldBe(
            0, "a dresden operator's event was filed against munich");
    }

    [Fact]
    public async Task A_multi_fab_operator_naming_no_fab_is_refused()
    {
        using var events = await ClientFor(MultiFabOperator);

        var refused = await events.PostAsJsonAsync("/events/manual", Body("AmbiguousKind"));

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("EVENT_FAB_REQUIRED");
    }

    [Fact]
    public async Task A_multi_fab_operator_naming_one_of_their_fabs_is_accepted()
    {
        using var events = await ClientFor(MultiFabOperator);

        var created = await events.PostAsJsonAsync(
            "/events/manual?fabId=dresden", Body("NamedKind"));

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));
    }

    /// <summary>
    /// SC-003, and the assertion that matters: <b>403 is not enough</b>. A
    /// refusal that had already enqueued would place the event in Munich's
    /// stream while reporting it had been stopped, so this checks Munich's
    /// listing afterwards (FR-007).
    /// </summary>
    [Fact]
    public async Task Naming_a_fab_the_caller_does_not_hold_ingests_nothing()
    {
        var kind = $"Injected{Guid.NewGuid():N}"[..24];

        using var dresden = await ClientFor(DresdenOperator);
        var refused = await dresden.PostAsJsonAsync(
            "/events/manual?fabId=munich", Body(kind));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await BodyAsync(refused));

        // The ingest channel is asynchronous, so give a successful write time
        // to land before concluding nothing did.
        await Task.Delay(TimeSpan.FromSeconds(3));

        using var munichReader = await ClientFor(MultiFabOperator);
        var listed = await munichReader.GetAsync($"/events?fabId=munich&kind={kind}");
        listed.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(listed));

        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();
        page.GetProperty("items").GetArrayLength().ShouldBe(
            0, "a refused write reached munich's stream anyway");
    }

    /// <summary>
    /// The number of events of this kind in the given fab, once the
    /// asynchronous ingest has had a chance to land. Polls up to 30 s while the
    /// count is zero and settles for a moment before reporting zero, so "it did
    /// not arrive" is a conclusion rather than a race.
    /// </summary>
    private static async Task<int> WaitForCountAsync(HttpClient reader, string fab, string kind)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            var count = await CountAsync(reader, fab, kind);
            if (count > 0 || DateTime.UtcNow >= deadline)
            {
                return count;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }
    }

    private static async Task<int> CountAsync(HttpClient reader, string fab, string kind)
    {
        var listed = await reader.GetAsync($"/events?fabId={fab}&kind={kind}");
        listed.StatusCode.ShouldBe(HttpStatusCode.OK);

        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("items").GetArrayLength();
    }

    private Task<HttpClient> ClientFor(string username) =>
        aspire.CreateAuthenticatedClientAsync("event-ingestion", username, PasswordFor(username));

    private static string PasswordFor(string username) => username switch
    {
        DresdenOperator => DresdenOperatorPassword,
        MultiFabOperator => MultiFabOperatorPassword,
        _ => throw new ArgumentOutOfRangeException(nameof(username), username, "no seeded password for this username"),
    };

    private static IngestManualEventBody Body(string kind) => new IngestManualEventBodyBuilder()
        .WithDeviceId("scoping-device")
        .WithKind(kind)
        .WithOccurredAt(DateTimeOffset.UtcNow)
        .WithNote("spec 018 scoping")
        .Build();

    private async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}" +
        $"event-ingestion log:{Environment.NewLine}{aspire.RecentLogs("event-ingestion")}";
}
