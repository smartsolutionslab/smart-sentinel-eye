using System.Net.Mime;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.ServiceDefaults.Authorization;

namespace SmartSentinelEye.ServiceDefaults.Tests.Authorization;

public class ScopeRefusalResultHandlerTests
{
    private const string ScopesHeader = "X-Test-Scopes";

    [Fact]
    public async Task A_caller_without_the_scope_is_told_which_one_the_action_needs()
    {
        var (status, contentType, body) = await CallAsync("/guarded", Scope.Sse.Cameras.Read);

        status.ShouldBe(StatusCodes.Status403Forbidden);
        contentType.ShouldBe("application/problem+json");
        var problem = JsonDocument.Parse(body).RootElement;
        problem.GetProperty("title").GetString().ShouldBe("SCOPE_NOT_GRANTED");
        problem.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status403Forbidden);
        problem.GetProperty("detail").GetString().ShouldNotBeNull().ShouldContain(Scope.Sse.Rules.Write);
    }

    [Fact]
    public async Task A_caller_with_the_scope_reaches_the_endpoint()
    {
        var (status, _, body) = await CallAsync("/guarded", Scope.Sse.Rules.Write);

        status.ShouldBe(StatusCodes.Status200OK);
        body.ShouldBe("reached");
    }

    [Fact]
    public async Task An_anonymous_caller_is_still_challenged_and_told_nothing_about_scopes()
    {
        var (status, _, body) = await CallAsync("/guarded", scopes: null);

        status.ShouldBe(StatusCodes.Status401Unauthorized);
        body.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refusal_no_scope_caused_keeps_the_default_answer()
    {
        var (status, _, body) = await CallAsync("/role", Scope.Sse.Rules.Write);

        status.ShouldBe(StatusCodes.Status403Forbidden);
        body.ShouldBeEmpty();
    }

    private static async Task<(int Status, string? ContentType, string Body)> CallAsync(string path, string? scopes)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(HeaderScopes.Name)
            .AddScheme<AuthenticationSchemeOptions, HeaderScopes>(HeaderScopes.Name, null);
        builder.Services.AddAuthorizationBuilder().AddScopePolicies(Scope.All);
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/guarded", () => Results.Text("reached", MediaTypeNames.Text.Plain)).RequireScope(Scope.Sse.Rules.Write);
        app.MapGet("/role", () => "reached").RequireAuthorization(policy => policy.RequireRole("nobody"));
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        using HttpClient client = new() { BaseAddress = new Uri(address) };
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        if (scopes is not null)
        {
            request.Headers.Add(ScopesHeader, scopes);
        }

        using var response = await client.SendAsync(request);
        return (
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.MediaType,
            await response.Content.ReadAsStringAsync());
    }

    private sealed class HeaderScopes(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "header-scopes";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(ScopesHeader, out var scopes))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim("scope", scopes.ToString())], Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Name)));
        }
    }
}
