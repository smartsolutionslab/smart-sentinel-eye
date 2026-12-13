using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Npgsql;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;
using Xunit.Abstractions;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// The paths around the publish race that a fix can miss: a revert, two publishes back to
/// back, and a request refused before it writes. The race is held at the database as in
/// LayoutFramesFollowTheCommitIntegrationTests, and every frame is checked against a read
/// issued when it arrives, because that read is what a kiosk does with it.
/// </summary>
[Collection(AspireCollection.Name)]
public class LayoutFramesFollowTheCommitAdversarialIntegrationTests(AspireFixture aspire, ITestOutputHelper output)
    : IAsyncLifetime
{
    private const string Published = "LayoutRevisionPublished";
    private const string Archived = "LayoutRevisionArchived";

    private static readonly TimeSpan BlockedDeadline = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FrameDeadline = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SettleWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(6);

    public async Task InitializeAsync()
    {
        await aspire.ResetLayoutCompositionAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_revert_that_loses_the_version_race_sends_no_archived_frame_and_the_revision_stays_published()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: false);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"UPDATE layouts SET version = version + 1 WHERE layout_id = '{race.Layout}'");

        var request = race.Admin.SendAsync(race.Post("revisions/1/revert", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.FramesOf(Archived).ShouldBeEmpty("a revert announced itself while its write was still uncommitted");

        await race.ReleaseAsync(commit: true);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("AGGREGATE_VERSION_STALE");

        await Task.Delay(SilenceWindow);
        race.FramesOf(Archived).ShouldBeEmpty(
            "a revert that lost the race sent every cell showing the layout back to the picker while it stayed live");

        var fetched = await race.Admin.GetFromJsonAsync<JsonElement>($"/layouts/{race.Layout}");
        StateOf(fetched, 1).ShouldBe("Published");
    }

    [Fact]
    public async Task A_revert_that_commits_sends_its_archived_frame_only_after_the_commit()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: false);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"SELECT 1 FROM layouts WHERE layout_id = '{race.Layout}' FOR UPDATE");

        var request = race.Admin.SendAsync(race.Post("revisions/1/revert", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.FramesOf(Archived).ShouldBeEmpty("a revert announced itself while its write was still uncommitted");

        await race.ReleaseAsync(commit: false);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var reading = await race.ReadingOfAsync(Archived, 1, FrameDeadline);
        reading.State.ShouldBe("Draft", "the Archived frame of a revert was read before the revert committed");
    }

    [Fact]
    public async Task Frames_from_two_publishes_in_quick_succession_each_name_a_revision_already_committed()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: true);
        (await LayoutRequests.PostAsync(race.Admin, race.Layout, "revisions/2/publish")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(race.Admin, race.Layout, "draft")).EnsureSuccessStatusCode();
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"SELECT 1 FROM layouts WHERE layout_id = '{race.Layout}' FOR UPDATE");

        var request = race.Admin.SendAsync(race.Post("revisions/3/publish", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.Inconsistent().ShouldBeEmpty("a frame named a revision whose change had not committed when the frame was read");

        await race.ReleaseAsync(commit: false);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        foreach (var (type, revision) in new[] { (Archived, 1), (Published, 2), (Archived, 2), (Published, 3) })
        {
            await race.ReadingOfAsync(type, revision, FrameDeadline);
        }

        await Task.Delay(SettleWindow);
        output.WriteLine($"frames for two committed publishes: {string.Join(", ", race.Readings.Select(reading => reading.ToString()))}");
        race.Inconsistent().ShouldBeEmpty("a frame named a revision whose change had not committed when the frame was read");
    }

    [Fact]
    public async Task A_stale_or_missing_If_Match_changes_nothing_and_sends_no_frame()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: true);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);

        var stale = await race.Admin.SendAsync(race.Post("revisions/2/publish", version - 1));
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await stale.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("LAYOUT_REVISION_STALE");

        var unconditional = await race.Admin.PostAsync($"/layouts/{race.Layout}/revisions/2/publish", content: null);
        unconditional.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);

        await Task.Delay(SilenceWindow);
        race.Frames
            .Where(frame => frame.Type == Archived || frame.Revision != 1)
            .ShouldBeEmpty("a request refused before it wrote anything announced a change");

        var fetched = await race.Admin.GetFromJsonAsync<JsonElement>($"/layouts/{race.Layout}");
        StateOf(fetched, 1).ShouldBe("Published");
        StateOf(fetched, 2).ShouldBe("Draft");
    }

    private static string? StateOf(JsonElement layout, int revisionNumber) =>
        layout.GetProperty("revisions").EnumerateArray()
            .Single(revision => revision.GetProperty("revisionNumber").GetInt32() == revisionNumber)
            .GetProperty("state").GetString();

    private sealed record Reading(string Type, int Revision, string? State)
    {
        public bool IsConsistent => Type == Published
            ? State is "Published" or "Archived"
            : State == "Archived";

        public override string ToString() => $"{Type}({Revision}) read as {State}";
    }

    private sealed class Race : IAsyncDisposable
    {
        private readonly HubConnection hub;
        private readonly NpgsqlConnection connection;
        private NpgsqlTransaction? transaction;
        private int ownProcess;

        private Race(HttpClient admin, Guid layout, HubConnection hub, NpgsqlConnection connection)
        {
            Admin = admin;
            Layout = layout;
            this.hub = hub;
            this.connection = connection;
        }

        public HttpClient Admin { get; }

        public Guid Layout { get; }

        public ConcurrentQueue<(string Type, int Revision)> Frames { get; } = new();

        public ConcurrentQueue<Reading> Readings { get; } = new();

        public static async Task<Race> StartAsync(AspireFixture aspire, bool branchSecondRevision)
        {
            var admin = await aspire.CreateAdminClientAsync("layout-composition");
            var created = await admin.PostAsJsonAsync(
                "/layouts",
                new
                {
                    name = $"Adv-{Guid.NewGuid():N}"[..16],
                    grid = new { rows = 1, cols = 1 },
                    tiles = new[]
                    {
                        new
                        {
                            cameraIdentifier = await LayoutRequests.RegisterCameraAsync(aspire),
                            overlayIdentifier = (Guid?)null,
                            row = 0,
                            col = 0,
                        },
                    },
                });
            created.EnsureSuccessStatusCode();
            var layout = await created.Content.ReadFromJsonAsync<Guid>();
            (await LayoutRequests.PostAsync(admin, layout, "revisions/1/publish")).EnsureSuccessStatusCode();
            if (branchSecondRevision)
            {
                (await LayoutRequests.PostAsync(admin, layout, "draft")).EnsureSuccessStatusCode();
            }

            var accessToken = await aspire.GetAdminAccessTokenAsync();
            var hub = new HubConnectionBuilder()
                .WithUrl(
                    aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                    options => options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken))
                .Build();

            var connectionString = await aspire.App.GetConnectionStringAsync(AspireFixture.LayoutCompositionConnectionName)
                ?? throw new InvalidOperationException("The layout-composition connection string was not provisioned.");
            var connection = new NpgsqlConnection(connectionString);
            Race race = new(admin, layout, hub, connection);

            hub.On<JsonElement>(Published, payload => race.Record(Published, payload));
            hub.On<JsonElement>(Archived, payload => race.Record(Archived, payload));
            await hub.StartAsync();
            await connection.OpenAsync();

            return race;
        }

        public HttpRequestMessage Post(string relativeUrl, int version)
        {
            HttpRequestMessage request = new(HttpMethod.Post, $"/layouts/{Layout}/{relativeUrl}");
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");

            return request;
        }

        public IEnumerable<(string Type, int Revision)> FramesOf(string type) =>
            Frames.Where(frame => frame.Type == type);

        public IEnumerable<Reading> Inconsistent() => Readings.Where(reading => !reading.IsConsistent);

        public async Task HoldAsync(string statement)
        {
            transaction = await connection.BeginTransactionAsync();
            await using NpgsqlCommand lockRow = new(statement, connection, transaction);
            await lockRow.ExecuteNonQueryAsync();
            await using NpgsqlCommand pid = new("SELECT pg_backend_pid()", connection, transaction);
            ownProcess = (int)(await pid.ExecuteScalarAsync())!;
        }

        public async Task WaitUntilBlockedAsync(Task<HttpResponseMessage> request)
        {
            using CancellationTokenSource deadline = new(BlockedDeadline);
            while (true)
            {
                request.IsCompleted.ShouldBeFalse(
                    "the request finished instead of blocking on the held row, so nothing was held at the database");

                await using NpgsqlCommand blocked = new(
                    "SELECT count(*) FROM pg_stat_activity WHERE @pid = ANY(pg_blocking_pids(pid))",
                    connection,
                    transaction);
                blocked.Parameters.AddWithValue("pid", ownProcess);
                if ((long)(await blocked.ExecuteScalarAsync(deadline.Token))! >= 1)
                {
                    return;
                }

                await Task.Delay(100, deadline.Token);
            }
        }

        public async Task ReleaseAsync(bool commit)
        {
            var held = transaction ?? throw new InvalidOperationException("Nothing is held.");
            transaction = null;
            if (commit)
            {
                await held.CommitAsync();
            }
            else
            {
                await held.RollbackAsync();
            }
        }

        public async Task<Reading> ReadingOfAsync(string type, int revision, TimeSpan deadline)
        {
            using CancellationTokenSource timeout = new(deadline);
            while (true)
            {
                var reading = Readings.FirstOrDefault(candidate => candidate.Type == type && candidate.Revision == revision);
                if (reading is not null)
                {
                    return reading;
                }

                await Task.Delay(50, timeout.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync();
            }

            await connection.DisposeAsync();
            await hub.DisposeAsync();
            Admin.Dispose();
        }

        private void Record(string type, JsonElement payload)
        {
            if (payload.GetProperty("layout").GetGuid() != Layout)
            {
                return;
            }

            var revision = payload.GetProperty("revisionNumber").GetInt32();
            Frames.Enqueue((type, revision));
            _ = Task.Run(async () =>
            {
                var layout = await Admin.GetFromJsonAsync<JsonElement>($"/layouts/{Layout}");
                Readings.Enqueue(new Reading(type, revision, StateOf(layout, revision)));
            });
        }
    }
}
