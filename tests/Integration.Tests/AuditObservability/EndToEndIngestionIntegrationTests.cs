using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>
/// Spec 009 US1 (T055): registering a camera publishes
/// <c>CameraRegisteredV1</c> on the bus; the AuditObservability generic
/// subscriber records exactly one audit row for it, queryable via the read
/// API with the resource pivot resolved (<c>resource_kind = "camera"</c>,
/// <c>resource_identifier = &lt;cameraId&gt;</c>).
///
/// <para>
/// Camera events carry no fab, so the audit row is cross-fab (fab = null).
/// It reads as <c>operator</c> — an account that holds a fab — because that
/// is the case #1300 was about: the filter used to require <c>Fab != null</c>,
/// which hid every cross-fab row from every operator who belonged to a fab,
/// and therefore from everybody. This is the end-to-end proof it no longer
/// does.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class EndToEndIngestionIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task Registering_a_camera_produces_one_audit_row_with_the_camera_resource_pivot()
    {
        using var cameraAdmin = await aspire.CreateAdminClientAsync("camera-catalog");
        var cameraName = $"Audit-E2E-{Guid.CreateVersion7():N}";

        var body = new RegisterCameraBodyBuilder().WithName(cameraName).WithRtspUrl("rtsp://10.0.9.42/h264").Build();
        var register = await CameraRequests.RegisterAsync(cameraAdmin, body, "/cameras", CancellationToken.None);
        register.StatusCode.ShouldBe(HttpStatusCode.Created);
        var cameraId = await register.Content.ReadFromJsonAsync<Guid>();
        cameraId.ShouldNotBe(Guid.Empty);

        using var auditReader = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", "operator", SeededCredentials.Operator);

        var row = await PollForAuditRowAsync(auditReader, cameraId);

        row.GetProperty("eventKind").GetString().ShouldBe("CameraRegisteredV1");
        row.GetProperty("resourceKind").GetString().ShouldBe("camera");
        row.GetProperty("resourceIdentifier").GetString().ShouldBe(cameraId.ToString());
        row.GetProperty("payload").GetString()!.ShouldContain(cameraName);
    }

    private static async Task<JsonElement> PollForAuditRowAsync(HttpClient auditReader, Guid cameraId)
    {
        var query = $"/audit?eventKind=CameraRegisteredV1&resourceIdentifier={cameraId}&pageSize=10";

        for (var attempt = 0; attempt < 40; attempt++)
        {
            var response = await auditReader.GetAsync(query);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);

            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            var rows = page.GetProperty("rows");
            if (rows.GetArrayLength() == 1)
            {
                return rows[0];
            }

            rows.GetArrayLength().ShouldBeLessThanOrEqualTo(1,
                "the unique event_identifier constraint must keep redeliveries to one row");
            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new Xunit.Sdk.XunitException(
            $"No audit row for CameraRegisteredV1 / {cameraId} appeared within 20s.");
    }
}
