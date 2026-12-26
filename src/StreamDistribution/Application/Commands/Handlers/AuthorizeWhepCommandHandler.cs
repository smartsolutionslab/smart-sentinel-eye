using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Auth;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;

public sealed class AuthorizeWhepCommandHandler(
    IWhepAuthValidator whepAuth,
    IStreamRepository streams,
    ILogger<AuthorizeWhepCommandHandler> logger)
    : ICommandHandler<AuthorizeWhepCommand, Result<MediaMtxPath, AuthorizeWhepError>>
{
    /// <summary>
    /// Watching a stream is a read, so this gate asks for the read scope.
    ///
    /// <para>
    /// Spec 041: this asked for the management bundle <em>alone</em>, so no
    /// kiosk could pass it — not the browser kiosk, and not an enrolled device,
    /// whose bundle has never carried it. Constitution §VIII says a kiosk holds
    /// view-only scopes, and watching video is the view.
    /// </para>
    /// </summary>
    private const string RequiredScope = "sse.streams.read";

    public async Task<Result<MediaMtxPath, AuthorizeWhepError>> HandleAsync(
        AuthorizeWhepCommand command,
        CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        (var path, var bearerToken, var action, var reportedAction) = command;

        // The action is answered before the token, and that order is the point:
        // an absent or unpermitted action is refused whatever the caller holds,
        // so answering the token first would hand a publish a 401 — the status
        // that invites the client back with credentials, when no credential can
        // make this request acceptable.
        var actionRefusal = RefuseByAction(action, reportedAction, path);

        if (actionRefusal.HasValue)
        {
            return Failure(actionRefusal.Value);
        }

        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return Failure(AuthorizeWhepFailures.Unauthorized());
        }

        var authentication =
            await whepAuth.ValidateAsync(bearerToken, cancellationToken);

        if (authentication.IsFailure)
        {
            return Failure(RefusalFor(authentication.Error));
        }

        var subject = authentication.Value;

        if (!subject.Scopes.Contains(RequiredScope, StringComparer.Ordinal))
        {
            return Failure(AuthorizeWhepFailures.Forbidden());
        }

        var stream = await streams.GetByPathAsync(path, cancellationToken);

        var streamRefusal = RefuseByStream(stream, subject, path);

        if (streamRefusal.HasValue)
        {
            return Failure(streamRefusal.Value);
        }

        return Success(path);
    }

    private Option<AuthorizeWhepError> RefuseByAction(
        Option<MediaMtxAction> action,
        Option<ReportedMediaMtxAction> reportedAction,
        MediaMtxPath path)
    {
        if (!action.HasValue)
        {
            RefuseUnknownAction(reportedAction, path);
            return Option<AuthorizeWhepError>.Some(AuthorizeWhepFailures.ActionUnknown());
        }

        // Nothing in this product publishes through this hook: every path is fed
        // by MediaMTX pulling the camera's RTSP source. Until now the only thing
        // refusing a publisher was MediaMTX itself declining them on a path with
        // a static `source` (MediaMtxRtspGateway.cs:32) — another component's
        // configuration file rather than this code, and one nobody here would
        // notice losing.
        //
        // Api is refused here too, defensively: production never reaches this
        // handler for it — StreamEndpoints.AuthorizeWhep branches an api action
        // to AuthorizeMediaMtxApiCommandHandler before this command is even
        // constructed (ADR-0171), because api carries no stream path and no
        // bearer. But this handler's own job is to decide what a bearer token
        // and a scope can authorize, and nothing they grant should ever admit a
        // control-API call — if a future caller ever did reach this path with
        // Api, a WHEP viewer's token must not be mistaken for the control-API
        // secret.
        if (action.Value == MediaMtxAction.Publish || action.Value == MediaMtxAction.Api)
        {
            logger.RefusedWhepAction(action.Value, path);
            return Option<AuthorizeWhepError>.Some(AuthorizeWhepFailures.ActionNotPermitted());
        }

        return Option<AuthorizeWhepError>.None;
    }

    private Option<AuthorizeWhepError> RefuseByStream(
        Option<Stream> stream,
        WhepAuthSubject subject,
        MediaMtxPath path)
    {
        // ADR-0161. Before the stream-state check, so a caller refused on fab
        // learns nothing about whether the stream happens to be online — this
        // hides stream *health*, not stream *existence*: a registered path in
        // another fab now answers 403 where an unregistered one still answers
        // 200 (see below), which is a real, disclosed existence oracle
        // (ADR-0161 Consequences), not the same shape spec 016 FR-006 gives
        // the read path.
        // An unregistered path (no stream at all) is unaffected — falls
        // through to admission, unchanged from today (WhepAuthIntegrationTests
        // already documents why: MediaMTX itself 404s a nonexistent source).
        if (stream.HasValue && !subject.Fabs.Contains(stream.Value.Fab.Value, StringComparer.Ordinal))
        {
            logger.RefusedWhepFab(subject.Subject, path, stream.Value.Fab);
            return Option<AuthorizeWhepError>.Some(AuthorizeWhepFailures.FabNotAuthorized());
        }

        if (stream.HasValue && stream.Value.State == StreamState.Offline)
        {
            return Option<AuthorizeWhepError>.Some(AuthorizeWhepFailures.StreamUnavailable());
        }

        // The path should already be gone; this covers one that outlived the retire (ADR-0199).
        if (stream.HasValue && stream.Value.State == StreamState.Retired)
        {
            return Option<AuthorizeWhepError>.Some(AuthorizeWhepFailures.StreamRetired());
        }

        return Option<AuthorizeWhepError>.None;
    }

    /// <summary>
    /// Both are 401 and neither admits anything; they differ in what they tell
    /// the operator reading the response. Saying "missing, malformed, or expired"
    /// about a token nothing ever read sends them hunting a credential while the
    /// realm is the thing that is down (spec 119 FR-002).
    /// </summary>
    private static AuthorizeWhepError RefusalFor(WhepAuthFailure failure) =>
        failure == WhepAuthFailure.IdentityProviderUnavailable
            ? AuthorizeWhepFailures.IdentityProviderUnavailable()
            : AuthorizeWhepFailures.Unauthorized();

    /// <summary>
    /// The refusal is identical either way — <c>WHEP_ACTION_UNKNOWN</c>, 403,
    /// same detail back to MediaMTX. Only the diagnosis differs, and it has to:
    /// a field that moved and a field that was renamed are two different things
    /// to go and read the release notes about, and spec 074's single hedged
    /// message told an operator neither (spec 115, issue #2105).
    ///
    /// <para>
    /// What arrived is a log field and never part of the answer. Echoing it back
    /// to the sender would reflect input across a trust boundary for no
    /// diagnostic gain — the operator reads it here.
    /// </para>
    /// </summary>
    private void RefuseUnknownAction(Option<ReportedMediaMtxAction> reportedAction, MediaMtxPath path)
    {
        if (reportedAction.HasValue)
        {
            logger.RefusedUnrecognisedWhepAction(reportedAction.Value, path);
        }
        else
        {
            logger.RefusedAbsentWhepAction(path);
        }
    }
}
