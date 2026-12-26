using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

/// <summary>
/// Spec 029 T032 — every correction is attributable, and only real corrections
/// are recorded (FR-011).
///
/// <para>
/// The no-op case is the one worth having. From the endpoint, re-submitting the
/// address a camera already has and genuinely changing it both answer 204; the
/// difference shows only here, as a row that should not exist.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class CameraAddressAuditIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MunichOperator = "op-3@munich.test";
    private const string OperatorPassword = SeededCredentials.Op3Munich;
    private const string CorrectedUrl = "rtsp://10.0.5.44/h264";

    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_correction_is_audited_once_and_names_the_operator()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);

        await CorrectAsync(cameras, camera, CorrectedUrl);

        var audited = await PollForAuditAsync(camera);

        audited.Url.ShouldBe("rtsp://10.0.5.44");
        audited.PreviousUrl.ShouldBe("rtsp://10.0.5.12", "the trail records what changed, not merely that it did");

        // Not the system actor. If the metadata lost the operator the row would
        // fall back to it, and the trail would say the system corrected a
        // camera nobody asked it to.
        audited.Actor.ShouldNotBe(Guid.Empty);
    }

    /// <summary>
    /// Idempotency as no event, not no error — spec 028's lesson, in the place
    /// it hides. A second correction to the same address answers 204 exactly as
    /// the first did.
    /// </summary>
    [Fact]
    public async Task Re_submitting_the_same_address_adds_no_second_audit_row()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);

        await CorrectAsync(cameras, camera, CorrectedUrl);
        await PollForAuditAsync(camera);

        // Same address again. 204 either way, so the endpoint cannot tell us
        // whether this was a no-op.
        await CorrectAsync(cameras, camera, CorrectedUrl);

        // Settle: a duplicate arrives after the first, so counting immediately
        // would be exactly the wrong moment to stop looking.
        await Task.Delay(TimeSpan.FromSeconds(3));

        (await CountAsync(camera)).ShouldBe(1,
            "a correction that changed nothing must not announce, or the trail records a change that never happened");
    }

    /// <summary>
    /// Spec 377 (#2977): a credential carried in a camera URL's query string reaches neither the stored
    /// audit row nor what the audit API answers. A same-origin change keeps the trail honest with
    /// <c>DetailChanged</c> instead.
    /// </summary>
    [Fact]
    public async Task A_query_string_credential_reaches_neither_the_audit_row_nor_the_audit_api()
    {
        var marker = $"SECRET-{Guid.CreateVersion7():N}";
        var changedMarker = $"SECRET2-{Guid.CreateVersion7():N}";
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras, $"rtsp://10.0.5.12/h264?token={marker}");

        await CorrectAsync(cameras, camera, $"rtsp://10.0.5.12/h264?token={changedMarker}");

        var registered = await PollForAuditRowAsync(camera, "CameraRegisteredV1");
        var changed = await PollForAuditRowAsync(camera, "CameraAddressChangedV1");
        registered.Payload.ShouldNotContain(marker);
        changed.Payload.ShouldNotContain(marker);
        changed.Payload.ShouldNotContain(changedMarker);
        using var changedPayload = JsonDocument.Parse(changed.Payload);
        changedPayload.RootElement.GetProperty("DetailChanged").GetBoolean().ShouldBeTrue();

        using var audit = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", "admin@munich.test", SeededCredentials.AdminMunich);
        var response = await audit.GetAsync($"/audit/{changed.AuditIdentifier}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain(marker);
        body.ShouldNotContain(changedMarker);
    }

    private async Task<(Guid AuditIdentifier, string Payload)> PollForAuditRowAsync(Guid camera, string eventKind)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var context =
                await aspire.CreateAuditObservabilityDbContextAsync();

            var rows = await context.Database
                .SqlQuery<string>($"""
                    SELECT audit_id::text || '|' || payload::text AS "Value"
                    FROM audit_events
                    WHERE event_kind = {eventKind}
                      AND payload->>'Camera' = {camera.ToString()}
                    """)
                .ToListAsync();

            if (rows.Count > 0)
            {
                var separator = rows[0].IndexOf('|', StringComparison.Ordinal);
                return (Guid.Parse(rows[0][..separator]), rows[0][(separator + 1)..]);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No {eventKind} audit row for camera {camera} within 30s.");
    }

    private async Task<HttpClient> ClientFor(string username) =>
        await aspire.CreateAuthenticatedClientAsync("camera-catalog", username, OperatorPassword);

    private static async Task CorrectAsync(HttpClient cameras, Guid camera, string rtspUrl)
    {
        var read = await cameras.GetAsync($"/cameras/{camera}");
        read.EnsureSuccessStatusCode();
        var version = (await read.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("version").GetInt32();

        HttpRequestMessage request = new(HttpMethod.Patch, $"/cameras/{camera}")
        {
            Content = JsonContent.Create(new PatchCameraBodyBuilder().WithRtspUrl(rtspUrl).Build()),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));

        (await cameras.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private async Task<(Guid Actor, string PreviousUrl, string Url)> PollForAuditAsync(Guid camera)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var context =
                await aspire.CreateAuditObservabilityDbContextAsync();

            var rows = await context.Database
                .SqlQuery<string>($"""
                    SELECT actor_identifier::text || '|' || (payload->>'PreviousUrl') || '|' || (payload->>'Url') AS "Value"
                    FROM audit_events
                    WHERE event_kind = 'CameraAddressChangedV1'
                      AND payload->>'Camera' = {camera.ToString()}
                    """)
                .ToListAsync();

            if (rows.Count > 0)
            {
                var parts = rows[0].Split('|');
                return (Guid.Parse(parts[0]), parts[1], parts[2]);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No CameraAddressChangedV1 audit row for camera {camera} within 30s.");
    }

    private async Task<int> CountAsync(Guid camera)
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        var rows = await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM audit_events
                WHERE event_kind = 'CameraAddressChangedV1'
                  AND payload->>'Camera' = {camera.ToString()}
                """)
            .ToListAsync();

        return rows[0];
    }

    private static async Task<Guid> RegisterAsync(HttpClient cameras, string rtspUrl = "rtsp://10.0.5.12/h264")
    {
        var name = $"audit-{Guid.CreateVersion7():N}"[..24];

        var body = new RegisterCameraBodyBuilder()
            .WithName(name)
            .WithRtspUrl(rtspUrl)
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
