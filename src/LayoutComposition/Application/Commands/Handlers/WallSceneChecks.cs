using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Wall;

namespace SmartSentinelEye.LayoutComposition.Application.Commands.Handlers;

internal enum SceneRefusal
{
    NotFound,
    OtherFab,
    NotPublished,
}

internal static class WallSceneChecks
{
    // In this order, so a caller learns "doesn't exist" and "exists elsewhere" apart from "exists but isn't Published".
    public static async Task<(SceneRefusal Refusal, LayoutIdentifier Scene)?> FirstRefusedSceneAsync(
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
                return (SceneRefusal.NotFound, scene);
            }

            if (sceneFab != fab)
            {
                return (SceneRefusal.OtherFab, scene);
            }
        }

        var published = await lookup.PublishedAmong(scenes, fab, cancellationToken);
        foreach (var scene in scenes)
        {
            if (!published.Contains(scene))
            {
                return (SceneRefusal.NotPublished, scene);
            }
        }

        return null;
    }
}
