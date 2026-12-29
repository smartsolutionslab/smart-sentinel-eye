using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Wall;

namespace SmartSentinelEye.LayoutComposition.Application.Commands.Handlers;

internal closed record SceneRefusal
{
    private SceneRefusal() { }

    public sealed record NotFound(LayoutIdentifier Scene) : SceneRefusal;

    public sealed record OtherFab(LayoutIdentifier Scene) : SceneRefusal;

    public sealed record NotPublished(LayoutIdentifier Scene) : SceneRefusal;
}

internal static class WallSceneChecks
{
    // In this order, so a caller learns "doesn't exist" and "exists elsewhere" apart from "exists but isn't Published".
    public static async Task<SceneRefusal?> FirstRefusedSceneAsync(
        this ILayoutPublicationLookup lookup,
        IReadOnlyList<LayoutIdentifier> scenes,
        FabIdentifier fab,
        CancellationToken cancellationToken)
    {
        var fabsOf = await lookup.FabsOf(scenes, cancellationToken);

        foreach (var scene in scenes)
        {
            if (!fabsOf.TryGetValue(scene, out var sceneFab))
            {
                return new SceneRefusal.NotFound(scene);
            }

            if (sceneFab != fab)
            {
                return new SceneRefusal.OtherFab(scene);
            }
        }

        var published = await lookup.PublishedAmong(scenes, fab, cancellationToken);

        return scenes
            .Where(scene => !published.Contains(scene))
            .Select(scene => (SceneRefusal)new SceneRefusal.NotPublished(scene))
            .FirstOrDefault();
    }
}
