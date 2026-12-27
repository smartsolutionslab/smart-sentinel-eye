using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Wall;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.Commands.Handlers;

public sealed class CreateWallCommandHandler(
    IWallRepository walls,
    ILayoutPublicationLookup lookup,
    IClock clock,
    ILogger<CreateWallCommandHandler> logger)
    : ICommandHandler<CreateWallCommand, Result<WallIdentifier, CreateWallError>>
{
    public async Task<Result<WallIdentifier, CreateWallError>> HandleAsync(
        CreateWallCommand command, CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        (var fab, var name, var scenes, var by) = command;

        var setViolation = Wall.ValidateScenes(scenes);
        if (setViolation.HasValue)
        {
            return Failure(CreateWallFailures.FromViolation(setViolation.Value, scenes.Count));
        }

        var sceneError = await ValidateScenesAsync(scenes, fab, cancellationToken);
        if (sceneError is not null)
        {
            return Failure(sceneError);
        }

        var existingName = await walls.FindByNameAsync(fab, name, cancellationToken);
        if (existingName.HasValue)
        {
            return Failure(CreateWallFailures.NameTaken(name.Value));
        }

        var wall = Wall.Create(fab, name, scenes, by, clock);
        walls.Add(wall);
        await walls.SaveAsync(cancellationToken);

        logger.CreatedWall(wall.Id, name, by);

        return Success(wall.Id);
    }

    private async Task<CreateWallError?> ValidateScenesAsync(
        IReadOnlyList<LayoutIdentifier> scenes, FabIdentifier fab, CancellationToken cancellationToken)
    {
        var refused = await lookup.FirstRefusedSceneAsync(scenes, fab, cancellationToken);

        return refused?.Refusal switch
        {
            null => null,
            SceneRefusal.NotFound => CreateWallFailures.SceneNotFound(refused.Value.Scene.Value),
            SceneRefusal.OtherFab => CreateWallFailures.SceneOtherFab(refused.Value.Scene.Value),
            SceneRefusal.NotPublished => CreateWallFailures.SceneNotPublished(refused.Value.Scene.Value),
            _ => throw new UnreachableException("FirstRefusedSceneAsync returned an undefined SceneRefusal."),
        };
    }
}
