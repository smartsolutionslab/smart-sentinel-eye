using System.Text.Json;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// A kiosk or wall abandons a renewal after ten seconds and tries again with the token it still holds.
/// Under rotation that token may already be spent, and the screen would be shut out for good (ADR-0131).
/// </summary>
public class RealmRefreshTokenRotationTests
{
    [Fact]
    public void The_realm_does_not_rotate_refresh_tokens()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RealmFile()));

        var rotates = document.RootElement.TryGetProperty("revokeRefreshToken", out var setting) && setting.GetBoolean();

        rotates.ShouldBeFalse(
            "the kiosk and wall apps retry with a refresh token whose answer never arrived; decide on ADR-0131's "
            + "constraint before switching rotation on.");
    }

    private static string RealmFile()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SmartSentinelEye.slnx")))
        {
            root = root.Parent;
        }

        root.ShouldNotBeNull();
        return Path.Combine(root.FullName, "src", "AppHost", "Realms", "smart-sentinel-eye-realm.json");
    }
}
