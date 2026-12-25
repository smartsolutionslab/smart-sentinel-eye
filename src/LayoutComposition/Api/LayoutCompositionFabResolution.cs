using System.Security.Claims;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Api;

/// <summary>
/// LayoutComposition's fab resolution, shared by <see cref="LayoutEndpoints"/> and
/// <see cref="WallEndpoints"/>.
/// </summary>
internal static class LayoutCompositionFabResolution
{
    /// <summary>
    /// LayoutComposition's binding of the shared decision table (ADR-0114) to
    /// its own <see cref="FabIdentifier"/>. The table itself lives in
    /// <see cref="FabResolution"/>; this feature adds no resolution mechanism,
    /// it applies the existing one (spec 017).
    ///
    /// <para>
    /// Only the two writes that create something use this: <c>POST /layouts</c>
    /// and <c>POST /walls</c>. The other writes address an existing layout or
    /// wall, which already has a fab — letting the caller name one there would
    /// allow the two to disagree.
    /// </para>
    /// </summary>
    internal static async Task<Result<FabIdentifier, IResult>> ResolveWriteFabAsync(
        ClaimsPrincipal user,
        string fabId,
        IFabAuthorizationGuard fabGuard,
        CancellationToken cancellationToken)
    {
        var resolution = await FabResolution.ResolveForWriteAsync(
            user, fabId, fabGuard, "LAYOUT_FAB_REQUIRED", cancellationToken);
        if (resolution.IsFailure)
        {
            return Result<FabIdentifier, IResult>.Failure(resolution.Error);
        }

        try
        {
            return Result<FabIdentifier, IResult>.Success(FabIdentifier.From(resolution.Value));
        }
        catch (ArgumentException ex)
        {
            return Result<FabIdentifier, IResult>.Failure(Results.Problem(
                title: "LAYOUT_INVALID_INPUT", detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest));
        }
    }

    /// <summary>
    /// Every fab the caller holds, with no narrowing — what the seven writes that
    /// address an existing layout or wall need.
    ///
    /// <para>
    /// They deliberately accept no <c>?fabId=</c>: the layout or wall already has a
    /// fab, so letting the caller name one would allow the two to disagree.
    /// The fabs are used to scope the lookup, so a layout or wall outside them is
    /// reported exactly as one that never existed (FR-006).
    /// </para>
    /// </summary>
    internal static Task<Result<IReadOnlyList<FabIdentifier>, IResult>> ResolveCallerFabsAsync(
        ClaimsPrincipal user,
        IFabAuthorizationGuard fabGuard,
        CancellationToken cancellationToken) =>
        ResolveReadFabsAsync(user, fabId: string.Empty, fabGuard, cancellationToken);

    internal static async Task<IResult> ForCallerFabsAsync(
        ClaimsPrincipal user,
        IFabAuthorizationGuard fabGuard,
        Func<IReadOnlyList<FabIdentifier>, Task<IResult>> dispatch,
        CancellationToken cancellationToken)
    {
        Ensure.That(dispatch).IsNotNull();

        var fabsResolution = await ResolveCallerFabsAsync(user, fabGuard, cancellationToken);

        return fabsResolution.IsFailure
            ? fabsResolution.Error
            : await dispatch(fabsResolution.Value);
    }

    /// <summary>
    /// The fabs a read may span. Unlike a write, nothing has to be chosen: a
    /// multi-fab caller listing sees all of theirs (FR-005).
    /// </summary>
    internal static async Task<Result<IReadOnlyList<FabIdentifier>, IResult>> ResolveReadFabsAsync(
        ClaimsPrincipal user,
        string fabId,
        IFabAuthorizationGuard fabGuard,
        CancellationToken cancellationToken)
    {
        var resolved =
            await FabResolution.ResolveForReadAsync(user, fabId, fabGuard, cancellationToken);

        return FabResolution.ParseUsable(resolved, FabIdentifier.From, "LAYOUT_FAB_REQUIRED");
    }
}
