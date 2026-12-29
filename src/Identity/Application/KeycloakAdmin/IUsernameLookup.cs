using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.KeycloakAdmin;

/// <summary>The realm's usernames, read when somebody asks: nothing here stores one. An unanswered question throws.</summary>
public interface IUsernameLookup
{
    /// <summary>An identifier nobody holds any more is left out of the answer.</summary>
    Task<IReadOnlyList<UsernameDto>> GetUsernamesAsync(
        IReadOnlyCollection<Guid> identifiers,
        CancellationToken cancellationToken);

    /// <summary>Matches the whole username, whatever its case.</summary>
    Task<Option<UsernameDto>> FindByUsernameAsync(string username, CancellationToken cancellationToken);
}
