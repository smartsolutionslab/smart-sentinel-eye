using System.Security.Claims;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Api;

/// <summary>
/// Identity's binding of the shared decision table (ADR-0114) to its own
/// <see cref="FabIdentifier"/>.
///
/// <para>
/// Shared by all three <c>List</c> endpoints (<c>KiosksEndpoints</c>,
/// <c>DevicesEndpoints</c>, <c>WebhookRotationEndpoints</c>) rather than
/// copied into each. Three private copies would drift, and the drift would
/// be a tenancy hole: a fix applied to one endpoint's copy but not
/// another's is exactly how a fab boundary quietly reopens (spec 183).
/// </para>
/// </summary>
internal static class IdentityFabResolution
{
    /// <summary>
    /// The fabs a read may span (spec 183 AS-1/AS-4). Omitting
    /// <see cref="FabReadRequest.Fab"/> spans every fab the caller holds; naming one
    /// narrows to it; naming one they do not hold is refused.
    /// </summary>
    public static async Task<Result<IReadOnlyList<FabIdentifier>, IResult>> ResolveReadFabsAsync(
        FabReadRequest read,
        IFabAuthorizationGuard fabGuard,
        string unusableFabErrorCode,
        CancellationToken cancellationToken)
    {
        var (user, fabId) = read;

        var resolved =
            await FabResolution.ResolveForReadAsync(user, fabId, fabGuard, cancellationToken);

        return FabResolution.ParseUsable(resolved, FabIdentifier.From, unusableFabErrorCode);
    }
}

/// <summary>
/// The caller and the fab they asked to read, carried together so that
/// <c>ResolveReadFabsAsync</c> stays within ADR-0084's four parameters.
/// </summary>
/// <param name="User">The authenticated caller whose fab groups bound the read.</param>
/// <param name="Fab">The fab named on the request; empty spans every fab the caller holds.</param>
internal sealed record FabReadRequest(ClaimsPrincipal User, string Fab);
