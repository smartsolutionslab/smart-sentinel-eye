using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Spec 006 T092 (#626). Filtering and cursor pagination, executed against the
/// real database and asserted on the rows that come back.
///
/// <para>
/// <b>Why this was missing while looking covered.</b> The unit tests for
/// <c>ListEventsQueryHandler</c> assert two validation failures — page size and
/// a malformed cursor — and say in their own summary that the filter and
/// pagination behaviour is left to an integration test, because the in-memory
/// LINQ provider cannot translate the handler's cursor chain. That was the right
/// call. The integration test it defers to checks that the query
/// <b>translates to SQL</b>, offline, without opening a connection.
/// </para>
///
/// <para>
/// Translating is not returning the right rows. Between the two files the path
/// looks tested from either end, and a filter that compiles to valid SQL and
/// selects the wrong events passes both. That is the gap here.
/// </para>
///
/// <para>
/// <b>Every case is scoped by a unique kind.</b> The events table is shared with
/// every other test in this collection and with anything the fixture's simulator
/// publishes, so an assertion on "how many events came back" would be a race.
/// The kind minted per run is the discriminator; each assertion is about a set
/// this test owns entirely.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class ListEventsFilteringTests(AspireFixture aspire)
{
    private const string Fab = "munich";

    /// <summary>
    /// FR-018. Each filter is asked for in isolation against a seeded set whose
    /// correct answer is known, so a filter that silently matches everything
    /// and one that silently matches nothing both fail.
    /// </summary>
    [Fact]
    public async Task Each_filter_narrows_to_the_events_it_names()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var kind = UniqueKind("Filter");

        var old = DateTimeOffset.UtcNow.AddHours(-2);
        var recent = DateTimeOffset.UtcNow.AddMinutes(-1);

        await SeedAsync(events, kind, device: "press-01", occurredAt: old);
        await SeedAsync(events, kind, device: "press-01", occurredAt: recent);
        await SeedAsync(events, kind, device: "press-02", occurredAt: recent);

        // The whole seeded set, so the per-filter answers below are read against
        // a known total rather than an assumed one.
        (await ListAsync(events, $"kind={kind}")).Count.ShouldBe(3);

        // Device.
        var press01 = await ListAsync(events, $"kind={kind}&deviceId=press-01");
        press01.Count.ShouldBe(2, "the device filter did not narrow to the device it names");
        press01.ShouldAllBe(e => e.GetProperty("device").GetString() == "press-01");

        // Kind — asserted by a kind nothing was seeded under, which is the case
        // that catches a predicate that quietly matches everything.
        (await ListAsync(events, $"kind={UniqueKind("Absent")}")).Count.ShouldBe(
            0, "a kind no event carries returned events anyway");

        // Occurred-at window.
        var since = await ListAsync(
            events, $"kind={kind}&occurredAfter={Iso(old.AddMinutes(1))}");
        since.Count.ShouldBe(2, "the occurredAfter filter did not exclude the older event");

        var before = await ListAsync(
            events, $"kind={kind}&occurredBefore={Iso(old.AddMinutes(1))}");
        before.Count.ShouldBe(1, "the occurredBefore filter did not exclude the newer events");

        // Source. Manual ingest stamps Source.Manual; nothing in this test
        // publishes as a machine, so a source filter naming the other one must
        // come back empty.
        (await ListAsync(events, $"kind={kind}&source=plc")).Count.ShouldBe(
            0, "events filed by an operator were returned under a machine source");
    }

    [Fact]
    public async Task A_time_filter_given_with_an_offset_selects_the_same_instant()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var kind = UniqueKind("Offset");
        var occurredAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        await SeedAsync(events, kind, device: "press-01", occurredAt: occurredAt);
        var before = occurredAt.AddMinutes(-1).ToOffset(TimeSpan.FromHours(2));
        var after = occurredAt.AddHours(1).ToOffset(TimeSpan.FromHours(-5));

        var matched = await ListAsync(
            events,
            $"kind={kind}&occurredAfter={Iso(before)}&occurredBefore={Iso(after)}"
                + $"&ingestedAfter={Iso(before)}&ingestedBefore={Iso(after)}");

        matched.Count.ShouldBe(1);
    }

    /// <summary>
    /// FR-018's cursor contract: pages pick up strictly after the previous one.
    ///
    /// <para>
    /// This is the case worth having. A cursor that skips an event or serves one
    /// twice produces a page that looks entirely reasonable in isolation — right
    /// shape, right fields, plausible count — and is only wrong when the pages
    /// are put back together. Walking the whole set and comparing it to what was
    /// seeded is the only assertion that can see it.
    /// </para>
    /// </summary>
    [Fact]
    public async Task Paging_through_a_set_yields_every_event_exactly_once()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var kind = UniqueKind("Page");
        const int seeded = 7;
        const int pageSize = 2;

        for (var i = 0; i < seeded; i++)
        {
            await SeedAsync(events, kind, device: $"line-{i}", occurredAt: DateTimeOffset.UtcNow);
        }

        List<Guid> walked = [];
        string? cursor = null;
        var pages = 0;

        do
        {
            var query = $"kind={kind}&pageSize={pageSize}"
                + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");

            var response = await events.GetAsync($"/events?fabId={Fab}&{query}");
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadFromJsonAsync<JsonElement>();

            foreach (var item in page.GetProperty("items").EnumerateArray())
            {
                walked.Add(item.GetProperty("eventIdentifier").GetGuid());
            }

            cursor = page.TryGetProperty("nextCursor", out var next)
                && next.ValueKind == JsonValueKind.String
                    ? next.GetString()
                    : null;

            // A cursor that never clears would page for ever; failing here says
            // that plainly instead of hanging the suite.
            (++pages).ShouldBeLessThanOrEqualTo(
                seeded + 2, "pagination did not terminate — the cursor is not advancing");
        }
        while (cursor is not null);

        walked.Count.ShouldBe(
            seeded,
            $"paging returned {walked.Count} events for a set of {seeded}: "
            + (walked.Count < seeded ? "the cursor skipped some" : "the cursor repeated some"));

        walked.Distinct().Count().ShouldBe(
            seeded, "the same event was served on more than one page");
    }

    /// <summary>
    /// Spec 360, #2938. Rows that share an <c>ingested_at</c> to the microsecond
    /// must still be served exactly once when a page boundary falls inside the
    /// tie. HTTP ingest cannot make a tie (the server stamps the time), so the
    /// rows are inserted directly.
    ///
    /// <para>
    /// Only Postgres can show the two things this rests on: a <c>timestamptz</c>
    /// read back, carried through the cursor as ticks and decoded, compares
    /// equal to the stored value; and its <c>uuid</c> comparison agrees with
    /// <c>ORDER BY event_id DESC</c>. .NET <c>Guid.CompareTo</c> and Postgres
    /// <c>uuid</c> order agree, so the expected order is computed with
    /// <c>Guid.CompareTo</c> over fully random version-7 identifiers.
    /// </para>
    /// </summary>
    [Fact]
    public async Task Paging_through_events_sharing_an_ingested_time_yields_each_exactly_once()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var kind = UniqueKind("Tied");

        // Now and a minute later: older months are removed, and the next one already has its partition.
        var now = DateTimeOffset.UtcNow;
        var tied = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond) + 1_234_560).AddMinutes(1);
        var (high, middle, low) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var older = Guid.CreateVersion7();
        List<Guid> tiedDescending = [high, middle, low];
        tiedDescending.Sort((left, right) => right.CompareTo(left));

        await using (var database = await aspire.CreateEventIngestionDbContextAsync())
        {
            await InsertAtAsync(database, kind, high, tied);
            await InsertAtAsync(database, kind, middle, tied);
            await InsertAtAsync(database, kind, low, tied);
            await InsertAtAsync(database, kind, older, tied.AddMinutes(-1));
        }

        List<Guid> walked = [];
        string? cursor = null;
        var pages = 0;

        do
        {
            var query = $"kind={kind}&pageSize=2"
                + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");

            var response = await events.GetAsync($"/events?fabId={Fab}&{query}");
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadFromJsonAsync<JsonElement>();

            walked.AddRange(
                page.GetProperty("items").EnumerateArray()
                    .Select(item => item.GetProperty("eventIdentifier").GetGuid()));

            cursor = page.TryGetProperty("nextCursor", out var next)
                && next.ValueKind == JsonValueKind.String
                    ? next.GetString()
                    : null;

            (++pages).ShouldBeLessThanOrEqualTo(
                4, "pagination did not terminate — the cursor is not advancing");
        }
        while (cursor is not null);

        walked.ShouldBe(
            [.. tiedDescending, older],
            "the cursor skipped or repeated events that share an ingested time");
    }

    private static async Task InsertAtAsync(
        EventIngestionDbContext database, string kind, Guid identifier, DateTimeOffset ingestedAt)
    {
        await database.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO events (event_id, fab_id, source, device_id, kind, occurred_at, ingested_at, payload, version)
            VALUES ({0}, 'munich', 'manual', 'tie-device', {1}, {2}, {2}, '{{}}'::jsonb, 0)
            """,
            identifier,
            kind,
            ingestedAt);
    }

    // ---- seeding and reading -------------------------------------------------

    /// <summary>
    /// Unique per run, and legal: `Kind` must start with an uppercase letter and
    /// carry only letters or digits, so the prefix is capitalised here rather
    /// than trusted from the call site. A hex suffix satisfies the rest.
    /// </summary>
    private static string UniqueKind(string prefix) =>
        $"{char.ToUpperInvariant(prefix[0])}{prefix[1..]}{Guid.NewGuid():N}"[..16];

    private static string Iso(DateTimeOffset moment) =>
        Uri.EscapeDataString(moment.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

    private static async Task SeedAsync(
        HttpClient events, string kind, string device, DateTimeOffset occurredAt)
    {
        var filed = await events.PostAsJsonAsync(
            $"/events/manual?fabId={Fab}",
            new IngestManualEventBodyBuilder()
                .WithDeviceId(device)
                .WithKind(kind)
                .WithOccurredAt(occurredAt)
                .WithSeededBy(nameof(ListEventsFilteringTests))
                .Build());

        filed.EnsureSuccessStatusCode();
    }

    private static async Task<IReadOnlyList<JsonElement>> ListAsync(HttpClient events, string query)
    {
        var response = await events.GetAsync($"/events?fabId={Fab}&{query}&pageSize=100");
        response.EnsureSuccessStatusCode();

        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. page.GetProperty("items").EnumerateArray()];
    }
}
