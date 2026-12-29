using Microsoft.Extensions.Options;
using SmartSentinelEye.ScenarioSimulator.CameraCatalog;
using SmartSentinelEye.ScenarioSimulator.Scenario;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ScenarioSimulator.CameraSim;

/// <summary>
/// Gives camera-sim back the paths it lost, at start and then every <see cref="Interval"/>. It holds them in
/// memory only, and <c>CameraRegisteredV1</c> comes once per camera. A path that is there is left alone:
/// replacing it would interrupt whoever is watching.
/// </summary>
public sealed class CameraSimSweep(
    CameraCatalogClient catalog,
    CameraSimProvisioner provisioner,
    ClipLibrary clips,
    IOptions<ScenarioOptions> scenarioOptions,
    TimeProvider timeProvider,
    ILogger<CameraSimSweep> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    // Every address read is audited, so an address is read once per version of its camera.
    private readonly Dictionary<Guid, (int Version, Option<string> Path)> knownPaths = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunPassAsync(stoppingToken);
            await Task.Delay(Interval, timeProvider, stoppingToken);
        }
    }

    private async Task RunPassAsync(CancellationToken cancellationToken)
    {
        try
        {
            var assets = ActiveAssets();
            await RestoreAssetsAsync(assets, cancellationToken);
            await RestoreCatalogCamerasAsync(assets, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.CameraSimSweepFailed(ex.Message);
        }
    }

    private async Task RestoreAssetsAsync(List<AssetDefinition> assets, CancellationToken cancellationToken)
    {
        foreach (var sim in assets.Select(asset => asset.Camera).Where(sim => clips.Exists(sim.Clip)))
        {
            if (!await provisioner.IsProvisionedAsync(sim.Path, cancellationToken))
            {
                await provisioner.ProvisionLoopPathAsync(sim.Path, sim.Clip, cancellationToken);
            }
        }
    }

    private async Task RestoreCatalogCamerasAsync(List<AssetDefinition> assets, CancellationToken cancellationToken)
    {
        var assetNames = assets.Select(asset => asset.Name).ToHashSet(StringComparer.Ordinal);
        var simulated = await catalog.ListSimulatedAsync(cancellationToken);

        foreach (var camera in simulated
            .Where(camera => camera.Fab != ScenarioFab.Name || !assetNames.Contains(camera.Name)))
        {
            try
            {
                await RestoreAsync(camera, cancellationToken);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is not null)
            {
                // Answered, so the server is up and only this camera is refused; the others still get theirs.
                logger.SimulatedCameraNotRestored(camera.Camera, ex.Message);
            }
        }
    }

    private async Task RestoreAsync(SimulatedCamera simulated, CancellationToken cancellationToken)
    {
        var (camera, version, fab, name) = simulated;

        if (!knownPaths.TryGetValue(camera, out var known) || known.Version != version)
        {
            known = (version, await ReadPathAsync(camera, fab, cancellationToken));
            knownPaths[camera] = known;
        }

        if (known.Path.HasValue && !await provisioner.IsProvisionedAsync(known.Path.Value, cancellationToken))
        {
            await provisioner.ProvisionLabelledPathAsync(known.Path.Value, name, camera, cancellationToken);
        }
    }

    private async Task<Option<string>> ReadPathAsync(Guid camera, string fab, CancellationToken cancellationToken)
    {
        var address = await catalog.ReadAddressAsync(camera, fab, cancellationToken);

        return address.HasValue && RtspPath.TryExtract(address.Value, out var path)
            ? Option<string>.Some(path)
            : Option<string>.None;
    }

    private List<AssetDefinition> ActiveAssets()
    {
        var scenarios = scenarioOptions.Value;

        return [.. scenarios.Active
            .Where(scenarios.Scenarios.ContainsKey)
            .SelectMany(key => scenarios.Scenarios[key].Assets)];
    }
}
