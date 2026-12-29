using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Queries;

public sealed record GetUsernamesQuery(IReadOnlyCollection<Guid> Identifiers)
    : IQuery<Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>;
