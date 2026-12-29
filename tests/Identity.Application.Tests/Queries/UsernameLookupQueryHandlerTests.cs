using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Application.Queries;
using SmartSentinelEye.Identity.Application.Queries.Handlers;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Tests.Queries;

public class UsernameLookupQueryHandlerTests
{
    private static readonly UsernameDto Anna = new(Guid.CreateVersion7(), "anna@munich.test");
    private static readonly UsernameDto Ben = new(Guid.CreateVersion7(), "ben@munich.test");

    private readonly FakeUsernameLookup usernames = new(Anna, Ben);

    [Fact]
    public async Task Names_the_users_behind_the_identifiers()
    {
        var result = await GetNames().HandleAsync(new GetUsernamesQuery([Anna.Identifier]), CancellationToken.None);

        result.Value.ShouldBe([Anna]);
    }

    [Fact]
    public async Task Finds_the_user_with_a_username()
    {
        var result = await Find().HandleAsync(new FindUserQuery(Ben.Username), CancellationToken.None);

        result.Value.ShouldBe([Ben]);
    }

    [Fact]
    public async Task Answers_with_nobody_when_no_user_has_the_username()
    {
        var result = await Find().HandleAsync(new FindUserQuery("nobody"), CancellationToken.None);

        result.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unreachable_Keycloak_is_a_failure_that_keeps_the_cause_to_the_log()
    {
        usernames.Fault = new HttpRequestException("connection to 10.0.0.7 refused");

        UsernameLookupError[] errors =
        [
            (await GetNames().HandleAsync(new GetUsernamesQuery([Anna.Identifier]), CancellationToken.None)).Error,
            (await Find().HandleAsync(new FindUserQuery(Anna.Username), CancellationToken.None)).Error,
        ];

        foreach (var error in errors)
        {
            error.Status.ShouldBe(HttpStatusCode.BadGateway);
            error.Message.ShouldNotContain("10.0.0.7");
        }
    }

    private GetUsernamesQueryHandler GetNames() => new(usernames, NullLogger<GetUsernamesQueryHandler>.Instance);

    private FindUserQueryHandler Find() => new(usernames, NullLogger<FindUserQueryHandler>.Instance);

    private sealed class FakeUsernameLookup(params UsernameDto[] users) : IUsernameLookup
    {
        public Exception? Fault { get; set; }

        public Task<IReadOnlyList<UsernameDto>> GetUsernamesAsync(
            IReadOnlyCollection<Guid> identifiers,
            CancellationToken cancellationToken) =>
            AnswerAsync<IReadOnlyList<UsernameDto>>([.. users.Where(user => identifiers.Contains(user.Identifier))]);

        public Task<Option<UsernameDto>> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        {
            var found = users.FirstOrDefault(user => user.Username == username);

            return AnswerAsync(found is null ? Option<UsernameDto>.None : Option<UsernameDto>.Some(found));
        }

        private Task<TAnswer> AnswerAsync<TAnswer>(TAnswer answer) =>
            Fault is null ? Task.FromResult(answer) : Task.FromException<TAnswer>(Fault);
    }
}
