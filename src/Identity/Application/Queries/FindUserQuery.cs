using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Queries;

/// <summary>Answers with nobody or exactly one user.</summary>
public sealed record FindUserQuery(string Username)
    : IQuery<Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>;
