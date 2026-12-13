using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Npgsql;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;
using Xunit.Abstractions;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// A frame that leaves before its commit cannot be caught by timing, so the race is held at the
/// database: a second transaction locks the layout row, the request blocks in its UPDATE, and only
/// then does "no frame yet" mean something. Releasing the lock by rollback lets the request commit;
/// releasing it by commit makes the request lose the version race.
/// </summary>
[Collection(AspireCollection.Name)]
public class LayoutFramesFollowTheCommitIntegrationTests(AspireFixture aspire, ITestOutputHelper output) : IAsyncLifetime
{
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
    public async Task A_published_frame_arrives_only_after_its_commit_and_the_refetch_reads_the_new_revision()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: true);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"SELECT 1 FROM layouts WHERE layout_id = '{race.Layout}' FOR UPDATE");

        var request = race.Admin.SendAsync(race.Post("revisions/2/publish", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.Frames.ShouldBeEmpty("a frame left while the write was still uncommitted");

        await race.ReleaseAsync(commit: false);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        await race.WaitForFramesAsync(["LayoutRevisionArchived", "LayoutRevisionPublished"], FrameDeadline);
        await Task.Delay(SettleWindow);
        var published = race.Frames.Count(frame => frame.Type == "LayoutRevisionPublished");
        var archived = race.Frames.Count(frame => frame.Type == "LayoutRevisionArchived");
        output.WriteLine($"frames for the committed publish: Published={published}, Archived={archived}");

        var refetched = await race.Refetch.Task.WaitAsync(FrameDeadline);
        StateOf(refetched, 2).ShouldBe("Published");
        StateOf(refetched, 1).ShouldBe("Archived");
    }

    [Fact]
    public async Task A_publish_that_loses_the_version_race_sends_no_frame()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: true);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"UPDATE layouts SET version = version + 1 WHERE layout_id = '{race.Layout}'");

        var request = race.Admin.SendAsync(race.Post("revisions/2/publish", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.Frames.ShouldBeEmpty("a frame left while the write was still uncommitted");

        await race.ReleaseAsync(commit: true);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("AGGREGATE_VERSION_STALE");

        await Task.Delay(SilenceWindow);
        race.Frames.ShouldBeEmpty("a write that lost the race announced itself anyway");
    }

    [Fact]
    public async Task An_archive_that_loses_the_version_race_sends_no_frame_and_the_layout_stays_live()
    {
        await using var race = await Race.StartAsync(aspire, branchSecondRevision: false);
        var version = await LayoutRequests.VersionAsync(race.Admin, race.Layout);
        await race.HoldAsync($"UPDATE layouts SET version = version + 1 WHERE layout_id = '{race.Layout}'");

        var request = race.Admin.SendAsync(race.Post("revisions/1/archive", version));
        await race.WaitUntilBlockedAsync(request);
        await Task.Delay(SettleWindow);

        race.Frames.ShouldBeEmpty("a frame left while the write was still uncommitted");

        await race.ReleaseAsync(commit: true);
        var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await Task.Delay(SilenceWindow);
        race.Frames.ShouldBeEmpty("a write that lost the race announced itself anyway");

        var fetched = await race.Admin.GetFromJsonAsync<JsonElement>($"/layouts/{race.Layout}");
        StateOf(fetched, 1).ShouldBe("Published");
    }

    private static string? StateOf(JsonElement layout, int revisionNumber) =>
        layout.GetProperty("revisions").EnumerateArray()
            .Single(revision => revision.GetProperty("revisionNumber").GetInt32() == revisionNumber)
            .GetProperty("state").GetString();

    private sealed record Frame(string Type, int Revision);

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

        public ConcurrentQueue<Frame> Frames { get; } = new();

        public TaskCompletionSource<JsonElement> Refetch { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static async Task<Race> StartAsync(AspireFixture aspire, bool branchSecondRevision)
        {
            var admin = await aspire.CreateAdminClientAsync("layout-composition");
            var created = await admin.PostAsJsonAsync(
                "/layouts",
                new
                {
                    name = $"Race-{Guid.NewGuid():N}"[..16],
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

            hub.On<JsonElement>("LayoutRevisionPublished", payload => race.Record("LayoutRevisionPublished", payload));
            hub.On<JsonElement>("LayoutRevisionArchived", payload => race.Record("LayoutRevisionArchived", payload));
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

        public async Task WaitForFramesAsync(string[] types, TimeSpan deadline)
        {
            using CancellationTokenSource timeout = new(deadline);
            while (!types.All(type => Frames.Any(frame => frame.Type == type)))
            {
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
            Frames.Enqueue(new Frame(type, revision));
            if (type == "LayoutRevisionPublished")
            {
                _ = Task.Run(async () =>
                {
                    var layout = await Admin.GetFromJsonAsync<JsonElement>($"/layouts/{Layout}");
                    Refetch.TrySetResult(layout);
                });
            }
        }
    }
}
