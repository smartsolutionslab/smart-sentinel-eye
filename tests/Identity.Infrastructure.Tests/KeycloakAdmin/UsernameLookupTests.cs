using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;
using SmartSentinelEye.Identity.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.Identity.Infrastructure.Tests.KeycloakAdmin;

public class UsernameLookupTests
{
    private static readonly Guid Anna = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Ben = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private const string AnnaOnly = """[{"id":"11111111-1111-1111-1111-111111111111","username":"anna@munich.test"}]""";

    [Fact]
    public async Task Many_identifiers_are_asked_for_at_once_and_an_unknown_one_is_left_out()
    {
        StubKeycloakHandler keycloak = new((_, _) => AnnaOnly);

        var usernames = await ClientOver(keycloak).GetUsernamesAsync([Anna, Ben], CancellationToken.None);

        usernames.ShouldBe([new UsernameDto(Anna, "anna@munich.test")]);
        keycloak.Requests.ShouldHaveSingleItem().PathAndQuery.ShouldBe(
            $"/admin/realms/plant/users?search=id%3A{Anna}%20{Ben}&max=2&briefRepresentation=true");
    }

    [Fact]
    public async Task No_identifier_asks_Keycloak_nothing()
    {
        StubKeycloakHandler keycloak = new((_, _) => AnnaOnly);

        (await ClientOver(keycloak).GetUsernamesAsync([], CancellationToken.None)).ShouldBeEmpty();

        keycloak.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_username_cannot_add_to_the_question()
    {
        StubKeycloakHandler keycloak = new((_, _) => "[]");

        var found = await ClientOver(keycloak).FindByUsernameAsync("a&exact=false", CancellationToken.None);

        found.HasValue.ShouldBeFalse();
        keycloak.Requests.ShouldHaveSingleItem().PathAndQuery.ShouldBe(
            "/admin/realms/plant/users?username=a%26exact%3Dfalse&exact=true&briefRepresentation=true");
    }

    [Fact]
    public async Task A_refusal_is_not_an_empty_answer()
    {
        StubKeycloakHandler keycloak = new((_, _) => null) { Refuse = _ => HttpStatusCode.Forbidden };

        await Should.ThrowAsync<HttpRequestException>(
            () => ClientOver(keycloak).GetUsernamesAsync([Anna], CancellationToken.None));
        await Should.ThrowAsync<HttpRequestException>(
            () => ClientOver(keycloak).FindByUsernameAsync("anna@munich.test", CancellationToken.None));
    }

    private static HttpKeycloakAdminClient ClientOver(StubKeycloakHandler keycloak) =>
        new(new HttpClient(keycloak) { BaseAddress = new Uri("http://keycloak.test/") },
            Options.Create(new KeycloakAdminOptions { Realm = "plant" }),
            NullLogger<HttpKeycloakAdminClient>.Instance);
}
