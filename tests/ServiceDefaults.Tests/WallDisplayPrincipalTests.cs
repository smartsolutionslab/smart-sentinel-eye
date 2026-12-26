using System.Globalization;
using System.Security.Claims;

namespace SmartSentinelEye.ServiceDefaults.Tests;

public class WallDisplayPrincipalTests
{
    [Fact]
    public void A_wall_token_is_a_wall_display()
    {
        Principal(("azp", AuthenticationDefaults.KioskWallClientId)).IsWallDisplay().ShouldBeTrue();
    }

    [Theory]
    [InlineData("kiosk-web")]
    [InlineData("management-web")]
    [InlineData("kiosk-wall-extra")]
    public void Any_other_client_is_not(string client)
    {
        Principal(("azp", client)).IsWallDisplay().ShouldBeFalse();
    }

    [Fact]
    public void A_token_with_no_azp_is_not()
    {
        Principal(("sub", Guid.CreateVersion7().ToString())).IsWallDisplay().ShouldBeFalse();
    }

    [Fact]
    public void The_expiry_is_the_exp_claim_read_as_unix_seconds()
    {
        var expiry = Principal(("exp", "1798286400")).TokenExpiry();

        expiry.ShouldBe(DateTimeOffset.Parse("2026-12-26T12:00:00Z", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("soon")]
    public void A_missing_or_unreadable_exp_is_no_expiry(string? exp)
    {
        var principal = exp is null ? Principal(("sub", "x")) : Principal(("exp", exp));

        principal.TokenExpiry().ShouldBeNull();
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));
}
