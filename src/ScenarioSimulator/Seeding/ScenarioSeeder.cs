using Microsoft.Extensions.Options;
using SmartSentinelEye.ScenarioSimulator.CameraCatalog;
using SmartSentinelEye.ScenarioSimulator.Cues;
using SmartSentinelEye.ScenarioSimulator.Scenario;

namespace SmartSentinelEye.ScenarioSimulator.Seeding;

/// <summary>
/// Background service that, once on startup, reads the active scenario and seeds
/// it (ADR-0111). For each asset it seeds its declared variables first, then the
/// per-station overlay (Phase A, capturing its id + tile for the wall join) + the
/// highlight rule (Phase B), then registers the camera (Phase C) — which publishes
/// <c>CameraRegisteredV1</c>, consumed by <c>CameraRegisteredSimHandler</c> to
/// provision the loop path and, once all four stations are complete, create the
/// single 2×2 wall (Phase D). Idempotent throughout (stable names; 409/existing →
/// reuse), so a restart re-syncs without duplicating.
/// </summary>
public sealed class ScenarioSeeder(
    CameraCatalogClient catalog,
    OverlayDesignerClient overlays,
    AutomationRulesClient rules,
    SystemVariablesClient variables,
    AssetCorrelationTable correlation,
    IOptions<ScenarioOptions> scenarioOptions,
    WallSeeder wall,
    ILogger<ScenarioSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var scenarios = scenarioOptions.Value;
        var failed = 0;
        List<UnseededAsset> unseeded = [];

        // Every active scenario gets its cameras, overlays and rules. One missing
        // key skips only itself, so a typo in the list costs one plant and not
        // the run.
        foreach (var key in scenarios.Active)
        {
            if (!scenarios.Scenarios.TryGetValue(key, out var scenario))
            {
                logger.ScenarioNotFound(key);
                continue;
            }

            failed += await SeedScenarioAsync(key, scenario, scenarios.ClipsDirectory, unseeded, stoppingToken);
        }

        failed += await SeedAgainAsync(unseeded, stoppingToken);

        failed += await SeedWallsAsync(stoppingToken);

        // Said once, at the end, so a partial seed is a statement rather than
        // something a reader has to reconstruct from scattered warnings. A stack
        // whose simulator seeded eight of twelve assets looks identical from the
        // outside to one that seeded all twelve.
        if (failed > 0)
        {
            logger.SeedingIncomplete(failed);
        }
    }

    private async Task<int> SeedScenarioAsync(
        string key,
        ScenarioDefinition scenario,
        string clipsDirectory,
        List<UnseededAsset> unseeded,
        CancellationToken cancellationToken)
    {
        logger.SeedingScenario(scenario.Name, scenario.Assets.Count);

        // Loaded once per scenario and shared with every asset below:
        // the highlight's triggerSource derivation and the reaction
        // manifest pre-filter would otherwise each read the same
        // sidecar again. Scoped like the per-asset loop below, for the
        // same reason (StopHost) — an I/O or JSON fault here must cost
        // this scenario, not the whole simulator.
        Dictionary<string, ClipManifestLoadResult> manifestsByClip;
        try
        {
            manifestsByClip = ClipManifestLoader.LoadManifestsByClip(
                scenario.Assets.Select(asset => asset.Camera.Clip), clipsDirectory);
            ReportUnreachableTriggers(key, scenario.Assets, manifestsByClip);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.ScenarioManifestLoadFailed(key, ex.Message);
            return 1;
        }

        foreach (var asset in scenario.Assets)
        {
            // Scoped, not swallowed. This is a `BackgroundService`, so an
            // exception escaping here trips
            // `BackgroundServiceExceptionBehavior.StopHost` and kills the whole
            // simulator — the billet timeline, the CameraRegisteredV1 consumer
            // and the rest of the seeding pass — while every other service
            // stays healthy and the stack looks fine. That happened on a
            // transient 30 s HTTP timeout, and the timeouts recur on every
            // boot; only whether the retries fit the budget varies.
            //
            // So one asset's failure costs that asset: it is tried once more
            // after the others, and a second failure is logged as a warning
            // and reported as incomplete at the end — nothing here is
            // silent, which is the distinction the constitution draws.
            // `CameraSimReconciler` already treats a camera-sim outage this
            // way, and the guards inside `CameraCatalogClient` and
            // `OverlayDesignerClient` exist for exactly this reason, one call
            // at a time; this is the same protection at the loop.
            try
            {
                await SeedAssetAsync(key, asset, manifestsByClip, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unseeded.Add(new UnseededAsset(key, asset, manifestsByClip));
                logger.AssetSeedPostponed(key, asset.Key, ex.Message);
            }
        }

        logger.ScenarioSeeded(scenario.Name);
        return 0;
    }

    // On a cold stack the first call to a service can outlast its time limit, and a POST gets one attempt
    // (ADR-0143). By now the other assets have warmed the services up, and an asset can be seeded twice safely.
    private async Task<int> SeedAgainAsync(
        IReadOnlyList<UnseededAsset> unseeded,
        CancellationToken cancellationToken)
    {
        var failed = 0;

        foreach (var (key, asset, manifestsByClip) in unseeded)
        {
            try
            {
                await SeedAssetAsync(key, asset, manifestsByClip, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.AssetSeedFailed(key, asset.Key, ex.Message);
            }
        }

        return failed;
    }

    private sealed record UnseededAsset(
        string Scenario,
        AssetDefinition Asset,
        IReadOnlyDictionary<string, ClipManifestLoadResult> ManifestsByClip);

    private async Task SeedAssetAsync(
        string key,
        AssetDefinition asset,
        IReadOnlyDictionary<string, ClipManifestLoadResult> manifestsByClip,
        CancellationToken cancellationToken)
    {
        await SeedOverlayAndRuleAsync(key, asset, manifestsByClip, cancellationToken);

        // Record the id whether the camera was created or already
        // existed: it is what correlates the camera to its wall tile,
        // and CameraRegisteredV1 only supplies it for a genuinely new
        // one. Null means the read-back could not determine it (logged
        // there); the wall simply stays incomplete rather than the seed
        // failing.
        var camera = await catalog.RegisterCameraAsync(asset.Name, asset.Camera.Path, cancellationToken);
        if (camera.HasValue)
        {
            correlation.RecordCamera(asset.Camera.Path, camera.Value);
        }
    }

    // The event handler covers live registrations; this covers the restart
    // where every camera already exists, so no event fires and the walls
    // would otherwise never be rebuilt. Both are idempotent. Once, after all
    // scenarios: it tries every wall and skips the incomplete ones.
    private async Task<int> SeedWallsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await wall.TryCreateAsync(cancellationToken);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.WallSeedFailed(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// Seeds one asset's declared variables, overlay and highlight rule. Every
    /// name it creates is prefixed with <paramref name="scenario"/> — the
    /// literal used to be "rolling-mill" because there was only ever one
    /// plant, and three plants sharing an overlay name would each overwrite
    /// the last.
    /// </summary>
    private async Task SeedOverlayAndRuleAsync(
        string scenario,
        AssetDefinition asset,
        IReadOnlyDictionary<string, ClipManifestLoadResult> manifestsByClip,
        CancellationToken cancellationToken)
    {
        // Variables first (plan.md §5.4): a SetVariableValue reaction needs
        // to know, before any rule is seeded, which of this asset's declared
        // variables actually exist server-side.
        var seededVariables = await SeedVariablesAsync(asset, cancellationToken);

        if (asset.Overlay is null || asset.Tile is null)
        {
            // No overlay to key a HighlightOverlay rule to, but a
            // SetVariableValue reaction needs none — ReactionRuleSeed.From
            // already refuses HighlightOverlay on a null overlay and nothing
            // else, so only that subset is lost here (S2).
            await SeedReactionsAsync(
                new SeededAsset(scenario, asset, Overlay: null),
                seededVariables,
                manifestsByClip,
                cancellationToken);
            return;
        }

        var overlay = await SeedOverlayAsync(scenario, asset, cancellationToken);

        if (asset.Highlight is null)
        {
            logger.AssetMissingField(asset.Key, "highlight");
        }
        else
        {
            var cues = ScenarioStoryCheck.ValidCuesFor(asset, manifestsByClip);
            await SeedHighlightRuleAsync(
                HighlightRuleSeed.From(scenario, asset, overlay, cues),
                asset.Key,
                cancellationToken);
        }

        await SeedReactionsAsync(
            new SeededAsset(scenario, asset, overlay),
            seededVariables,
            manifestsByClip,
            cancellationToken);
    }

    private async Task<Guid> SeedOverlayAsync(
        string scenario,
        AssetDefinition asset,
        CancellationToken cancellationToken)
    {
        var definition = asset.Overlay!;
        var assetKey = asset.Camera.Path;
        OverlayLabel label = new(
            definition.Label,
            (decimal)definition.X,
            (decimal)definition.Y,
            (decimal)definition.Width,
            (decimal)definition.Height,
            (int)definition.FontSize);

        var overlay = await overlays.EnsureOverlayAsync($"{scenario}-{asset.Key}", [label], cancellationToken);
        correlation.RecordOverlay(scenario, assetKey, overlay, asset.Tile!.Row, asset.Tile.Col);
        return overlay;
    }

    private async Task SeedHighlightRuleAsync(
        HighlightSeedResult seedResult,
        string assetKey,
        CancellationToken cancellationToken)
    {
        switch (seedResult)
        {
            case HighlightSeedResult.Refused refused:
                logger.HighlightRuleRefused(assetKey, refused.Reason);
                break;
            case HighlightSeedResult.Valid valid:
                var highlightResult = await rules.EnsureRuleAsync(valid.Seed, cancellationToken);
                if (highlightResult is RuleSeedResult.Refused highlightRefused)
                {
                    logger.HighlightRuleRefused(assetKey, highlightRefused.Reason);
                }

                break;
        }
    }

    /// <summary>
    /// Seeds <see cref="AssetDefinition.Variables"/> (plan.md §3.3, §5.4) and
    /// returns the names that ended up existing server-side — either created
    /// or reused via a 409 read-back. A name whose seed was refused (a type
    /// mismatch against an already-existing variable) is absent from the
    /// result, which is exactly what <see cref="SeedReactionsAsync"/> needs to
    /// decide whether a <c>SetVariableValue</c> reaction has somewhere to write.
    /// <para>
    /// S1 (backend-reviewer, spec 289). Caught per variable, not left to
    /// the per-asset backstop: variables now seed first, so an I/O failure that
    /// propagated from here would cost the overlay, the legacy highlight, every
    /// reaction and the camera registration too, not just this one variable. A
    /// failed variable is treated as not-seeded — <see cref="SeedReactionsAsync"/>
    /// already skips exactly its dependent reactions via <paramref name="asset"/>-scoped
    /// <c>seededVariables</c>, so nothing else on the asset is lost. This is a
    /// deliberate departure from plan.md §5.4 as originally written, which
    /// allowed the broader blast radius.
    /// </para>
    /// </summary>
    private async Task<HashSet<string>> SeedVariablesAsync(AssetDefinition asset, CancellationToken cancellationToken)
    {
        HashSet<string> seeded = [with(StringComparer.Ordinal)];

        foreach (var variable in asset.Variables)
        {
            VariableSeedResult result;
            try
            {
                result = await variables.EnsureVariableAsync(variable, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.VariableSeedFailed(variable.Name, ex.Message);
                continue;
            }

            if (result is VariableSeedResult.Seeded)
            {
                seeded.Add(variable.Name);
            }
        }

        return seeded;
    }

    /// <summary>
    /// Seeds <see cref="AssetDefinition.Reactions"/> in file order (plan.md
    /// §5.4), after the legacy <see cref="HighlightDefinition"/>. A refused
    /// reaction is logged by name and skipped; the others still seed. A
    /// reaction whose trigger only a cue could satisfy is also skipped,
    /// without ever reaching <see cref="ReactionRuleSeed"/>, when this
    /// asset's clip's sidecar was itself refused (spec 289 US1, "malformed
    /// manifest") — nothing on the asset will ever emit that trigger, so
    /// seeding it would be a rule that can never fire.
    /// <para>
    /// S3 (backend-reviewer, spec 289). <see cref="ReactionRuleSeed.From"/>
    /// runs first, so its own refusal reasons (blank/undeclared variable) win
    /// over the generic "was not seeded" message; only a <em>valid</em>
    /// <c>SetVariableValue</c> seed whose variable <paramref name="seededVariables"/>
    /// does not record is skipped here — it, and only it, not every reaction on
    /// the asset (mirroring the manifest-refusal pre-filter above). A refused
    /// <see cref="RuleSeedResult"/> from <c>AutomationRulesClient</c> (issue B1,
    /// e.g. a predicate that fails to parse) is logged and skipped the same way.
    /// </para>
    /// </summary>
    private async Task SeedReactionsAsync(
        SeededAsset seededAsset,
        HashSet<string> seededVariables,
        IReadOnlyDictionary<string, ClipManifestLoadResult> manifestsByClip,
        CancellationToken cancellationToken)
    {
        var (scenario, asset, overlay) = seededAsset;

        if (asset.Reactions.Count == 0)
        {
            return;
        }

        // Loaded once per scenario by the caller, not reloaded here.
        var clip = manifestsByClip[asset.Camera.Clip];

        foreach (var reaction in asset.Reactions)
        {
            if (IsUnreachable(asset, reaction.When, clip))
            {
                logger.ReactionSkippedRefusedManifest(
                    asset.Key, reaction.Name, reaction.When.Source, reaction.When.Kind);
                continue;
            }

            var result = ReactionRuleSeed.From(scenario, asset, reaction, overlay);
            switch (result)
            {
                case ReactionSeedResult.Valid { Seed.Action: RuleSeedAction.SetVariableValue setVariable }
                    when !seededVariables.Contains(setVariable.VariableName):
                    logger.ReactionSkippedVariableRefused(asset.Key, reaction.Name, setVariable.VariableName);
                    break;
                case ReactionSeedResult.Valid valid:
                    await EnsureReactionRuleAsync(asset.Key, reaction.Name, valid.Seed, cancellationToken);
                    break;
                case ReactionSeedResult.Refused refused:
                    logger.ReactionRefused(asset.Key, reaction.Name, refused.Reason);
                    break;
            }
        }
    }

    private static bool IsUnreachable(
        AssetDefinition asset,
        ReactionTrigger when,
        ClipManifestLoadResult clip)
    {
        var (source, kind) = (when.Source, when.Kind);

        var sensorSatisfiesTrigger = asset.Sensors.Any(sensor =>
            string.Equals(sensor.Source, source, StringComparison.Ordinal)
            && string.Equals(sensor.Kind, kind, StringComparison.Ordinal));
        var cueSatisfiesTrigger = clip.Manifest.HasValue && clip.Manifest.Value.Cues.Any(cue =>
            string.Equals(cue.Source, source, StringComparison.Ordinal)
            && string.Equals(cue.Kind, kind, StringComparison.Ordinal));

        return !sensorSatisfiesTrigger && !cueSatisfiesTrigger && clip.Violations.Count > 0;
    }

    private async Task EnsureReactionRuleAsync(
        string assetKey,
        string reactionName,
        RuleSeed seed,
        CancellationToken cancellationToken)
    {
        var ruleResult = await rules.EnsureRuleAsync(seed, cancellationToken);
        if (ruleResult is RuleSeedResult.Refused ruleRefused)
        {
            logger.ReactionRefused(assetKey, reactionName, ruleRefused.Reason);
        }
    }

    /// <summary>Logs one <see cref="Log.ScenarioReactionUnreachable"/> warning per finding. Still seeds.</summary>
    private void ReportUnreachableTriggers(
        string scenario, List<AssetDefinition> assets, IReadOnlyDictionary<string, ClipManifestLoadResult> manifestsByClip)
    {
        foreach (var finding in ScenarioStoryCheck.Find(scenario, assets, manifestsByClip))
        {
            logger.ScenarioReactionUnreachable(finding.Scenario, finding.Asset, finding.Reaction, finding.Trigger);
        }
    }

    /// <summary>The asset whose reactions are being seeded: its scenario, its definition and the overlay seeded for it, if any.</summary>
    private readonly record struct SeededAsset(string Scenario, AssetDefinition Asset, Guid? Overlay);
}
