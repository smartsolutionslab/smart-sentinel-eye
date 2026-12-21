using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterDeviceBodyPinTests
{
    [Fact]
    public void The_register_device_body_as_written_today_serialises_device_type_then_device_identifier()
    {
        var device = "t180-fixed";

        // Row A: tests/Integration.Tests/Identity/CrossFabDisableIntegrationTests.cs:183 at the base (e901f682).
        // The same shape is written at CrossFabListIntegrationTests.cs:377, CrossFabRegistrationConflictIntegrationTests.cs:134,
        // IdempotencyKeyReuseIdentityIntegrationTests.cs:225, IdempotentRegistrationIntegrationTests.cs:122,
        // MqttAudienceIntegrationTests.cs:240, MqttPublishScopeIntegrationTests.cs:379, NFR002_MqttConnectAuthTests.cs:180,
        // OrphanedClientSweepIntegrationTests.cs:369, RegisteredClientConcurrencyIntegrationTests.cs:326,
        // RuntimeClientSubjectIntegrationTests.cs:138 and TokenAudienceIntegrationTests.cs:95.
        // AbsentDeviceIdentifierIsRefusedIntegrationTests.cs:102, :154 and :123 carry it too, and is not migrated.
        var rowA = new { deviceType = "plc", deviceIdentifier = device };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceType":"plc","deviceIdentifier":"t180-fixed"}""");
    }
}
