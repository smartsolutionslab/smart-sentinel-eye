using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

[Collection(AspireCollection.Name)]
public sealed class CameraRenameAuditIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MunichOperator = "op-3@munich.test";
    private const string OperatorPassword = SeededCredentials.Op3Munich;

    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_rename_is_audited_with_the_previous_name_and_the_operator()
    {
        using var cameras = await aspire.CreateAuthenticatedClientAsync(
            "camera-catalog",
            MunichOperator,
            OperatorPassword);
        var oldName = $"audit-{Guid.CreateVersion7():N}"[..24];
        var newName = $"renamed-{Guid.CreateVersion7():N}"[..24];
        var camera = await RegisterAsync(cameras, oldName);

        await RenameAsync(cameras, camera, newName);

        var audited = await PollForAuditAsync(camera);

        audited.PreviousName.ShouldBe(oldName, "the trail records what changed, not merely that it did");
        audited.Name.ShouldBe(newName);
        audited.Actor.ShouldNotBe(Guid.Empty);
        audited.Actor.ShouldBe(audited.RenamedBy, "the row's actor is the operator who renamed, not the system fallback");
        audited.Count.ShouldBe(1, "one rename announces once");
    }

    [Fact]
    public async Task A_combined_edit_is_audited_as_a_rename_and_an_address_change()
    {
        using var cameras = await aspire.CreateAuthenticatedClientAsync(
            "camera-catalog",
            MunichOperator,
            OperatorPassword);
        var camera = await RegisterAsync(cameras, $"audit-{Guid.CreateVersion7():N}"[..24]);
        var newName = $"renamed-{Guid.CreateVersion7():N}"[..24];
        HttpRequestMessage request = new(HttpMethod.Patch, $"/cameras/{camera}")
        {
            Content = JsonContent.Create(
                new PatchCameraBodyBuilder().WithName(newName).WithRtspUrl("rtsp://10.0.7.12/h264").Build()),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));

        (await cameras.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await PollForAuditAsync(camera)).Name.ShouldBe(newName);
        (await PollForAddressChangeAuditAsync(camera)).ShouldBe(1);
    }

    private async Task<int> PollForAddressChangeAuditAsync(Guid camera)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

            var rows = await context.Database
                .SqlQuery<string>($"""
                    SELECT actor_identifier::text AS "Value"
                    FROM audit_events
                    WHERE event_kind = 'CameraAddressChangedV1'
                      AND payload->>'Camera' = {camera.ToString()}
                    """)
                .ToListAsync();

            if (rows.Count > 0)
            {
                return rows.Count;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No CameraAddressChangedV1 audit row for camera {camera} within 30s.");
    }

    private static async Task RenameAsync(HttpClient cameras, Guid camera, string name)
    {
        var read = await cameras.GetAsync($"/cameras/{camera}");
        read.EnsureSuccessStatusCode();
        var version = (await read.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("version").GetInt32();

        HttpRequestMessage request = new(HttpMethod.Patch, $"/cameras/{camera}")
        {
            Content = JsonContent.Create(new PatchCameraBodyBuilder().WithName(name).Build()),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));

        (await cameras.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private async Task<(Guid Actor, string PreviousName, string Name, Guid RenamedBy, int Count)> PollForAuditAsync(Guid camera)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var context =
                await aspire.CreateAuditObservabilityDbContextAsync();

            var rows = await context.Database
                .SqlQuery<string>($"""
                    SELECT actor_identifier::text || '|' || (payload->>'PreviousName') || '|' || (payload->>'Name') || '|' || (payload->>'RenamedBy') AS "Value"
                    FROM audit_events
                    WHERE event_kind = 'CameraRenamedV1'
                      AND payload->>'Camera' = {camera.ToString()}
                    """)
                .ToListAsync();

            if (rows.Count > 0)
            {
                // Settle: a duplicate publish lands after the first row.
                await Task.Delay(TimeSpan.FromSeconds(3));
                rows = await context.Database
                    .SqlQuery<string>($"""
                        SELECT actor_identifier::text || '|' || (payload->>'PreviousName') || '|' || (payload->>'Name') || '|' || (payload->>'RenamedBy') AS "Value"
                        FROM audit_events
                        WHERE event_kind = 'CameraRenamedV1'
                          AND payload->>'Camera' = {camera.ToString()}
                        """)
                    .ToListAsync();
                var parts = rows[0].Split('|');
                return (Guid.Parse(parts[0]), parts[1], parts[2], Guid.Parse(parts[3]), rows.Count);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No CameraRenamedV1 audit row for camera {camera} within 30s.");
    }

    private static async Task<Guid> RegisterAsync(HttpClient cameras, string name)
    {
        var body = new RegisterCameraBodyBuilder()
            .WithName(name)
            .WithRtspUrl("rtsp://10.0.5.12/h264")
            .Build();
        var created = await CameraRequests.RegisterAsync(
            cameras,
            body,
            "/cameras",
            CancellationToken.None);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        return await created.Content.ReadFromJsonAsync<Guid>();
    }
}
