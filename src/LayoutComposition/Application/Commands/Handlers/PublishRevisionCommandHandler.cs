using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.Commands.Handlers;

public sealed class PublishRevisionCommandHandler(
    ILayoutRepository layouts,
    IClock clock,
    ILogger<PublishRevisionCommandHandler> logger)
    : ICommandHandler<PublishRevisionCommand, Result<LayoutRevisionNumber, PublishRevisionError>>
{
    public async Task<Result<LayoutRevisionNumber, PublishRevisionError>> HandleAsync(
        PublishRevisionCommand command,
        CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();
        (var fabs, var layoutIdentifier, var revisionNumber, var publishedBy, var expectedVersion) = command;

        var found = await layouts
            .GetByIdentifierAsync(fabs, layoutIdentifier, cancellationToken);
        if (!found.HasValue)
        {
            return Failure(PublishRevisionFailures.LayoutNotFound(layoutIdentifier.Value));
        }

        var layout = found.Value;

        // ADR-0113 Layer 1: refuse an edit built on a view of the chain that
        // has since moved. Checked before any mutation so nothing is applied
        // on top of stale intent.
        if (layout.Version != expectedVersion)
        {
            return Failure(PublishRevisionFailures.LayoutRevisionStale(layout.Name.Value, expectedVersion, layout.Version));
        }
        var revision = layout.Revisions.SingleOrDefault(candidate => candidate.Number == revisionNumber);
        if (revision is null)
        {
            return Failure(PublishRevisionFailures.LayoutRevisionNotFound(
                    layoutIdentifier.Value, revisionNumber.Value));
        }
        if (revision.State != LayoutRevisionState.Draft)
        {
            return Failure(PublishRevisionFailures.InvalidStateTransition(revision.State.Value));
        }

        var storedViolation = Layout.ValidateGrid(revision.Grid, revision.Tiles);
        if (storedViolation.HasValue)
        {
            return Failure(PublishRevisionFailures.StoredGridInvalid(layoutIdentifier.Value, storedViolation.Value));
        }

        layout.Publish(revisionNumber, publishedBy, clock);
        await layouts.SaveAsync(cancellationToken);

        logger.PublishedRevision(layout.Id, revisionNumber, publishedBy);

        return Success(revisionNumber);
    }
}
