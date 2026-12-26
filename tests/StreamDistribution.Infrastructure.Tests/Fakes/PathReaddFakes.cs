using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

/// <summary>
/// A stateful stand-in for MediaMTX's runtime path list: an add puts the path
/// into <see cref="Present"/>, so a second pass sees what the first one wrote.
/// Hand-written (ADR-0052); hooks run at the exact interleaving points the
/// race tests need.
/// </summary>
internal sealed class PathReaddGateway : IRtspGateway
{
    private readonly Dictionary<MediaMtxPath, string> sources = [];
    private readonly Dictionary<MediaMtxPath, Exception> addFailures = [];

    public IReadOnlySet<MediaMtxPath> Present => sources.Keys.ToHashSet();

    /// <summary>Paths an add arrived for while they were already present, as the real gateway's 400, GET, success branch.</summary>
    public List<MediaMtxPath> AlreadyRegistered { get; } = [];

    /// <summary>When set, every add throws this instance, after its attempt was written to <see cref="Calls"/>.</summary>
    public Exception? EveryAddFailure { get; private set; }

    /// <summary>When set, every remove throws this, after its attempt was written to <see cref="Calls"/>.</summary>
    public Exception? RemoveFailure { get; set; }

    public List<(MediaMtxPath Path, string Source)> Added { get; } = [];

    public List<MediaMtxPath> Removed { get; } = [];

    public List<(MediaMtxPath Path, string Source)> Patches { get; } = [];

    /// <summary>Shared with the snapshot's owner so a test can assert the order of reads and writes.</summary>
    public List<string>? Calls { get; set; }

    public Exception? ListFailure { get; set; }

    /// <summary>Runs after the present set was captured, before it is returned.</summary>
    public Action<PathReaddGateway>? AfterListCaptured { get; set; }

    /// <summary>Runs when an add arrives, before MediaMTX applies it.</summary>
    public Action<PathReaddGateway, MediaMtxPath>? BeforeAddApplied { get; set; }

    /// <summary>Runs after MediaMTX applied an add, before the call returns.</summary>
    public Action<PathReaddGateway, MediaMtxPath>? AfterAddApplied { get; set; }

    public void MarkPresent(MediaMtxPath path) => MarkPresent(path, "rtsp://unspecified/present");

    public void MarkPresent(MediaMtxPath path, string source) => sources[path] = source;

    public string SourceOf(MediaMtxPath path) => sources[path];

    public void FailEveryAddWith(Exception failure) => EveryAddFailure = failure;

    public void FailAddsFor(MediaMtxPath path, Exception failure) => addFailures[path] = failure;

    public void StopFailingAddsFor(MediaMtxPath path) => addFailures.Remove(path);

    public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
        CancellationToken cancellationToken)
    {
        Calls?.Add("mediamtx-list");
        if (ListFailure is { } failure)
        {
            throw failure;
        }

        IReadOnlyDictionary<MediaMtxPath, RtspPathHealth> captured = sources.Keys.ToDictionary(
            path => path,
            _ => new RtspPathHealth(IsReady: false, LastError: null, LastFrameAt: null, DetectedMode: TranscodeMode.Unknown));
        AfterListCaptured?.Invoke(this);

        return Task.FromResult(captured);
    }

    public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
    {
        Calls?.Add($"add {path}");
        BeforeAddApplied?.Invoke(this, path);

        if (EveryAddFailure is { } everyFailure)
        {
            throw everyFailure;
        }

        if (addFailures.TryGetValue(path, out var failure))
        {
            throw failure;
        }

        PathRegistration registration;
        if (sources.ContainsKey(path))
        {
            AlreadyRegistered.Add(path);
            registration = PathRegistration.AlreadyRegistered;
        }
        else
        {
            Added.Add((path, rtspSourceUrl));
            sources[path] = rtspSourceUrl;
            registration = PathRegistration.Created;
        }

        AfterAddApplied?.Invoke(this, path);

        return Task.FromResult(registration);
    }

    public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken)
    {
        Calls?.Add($"remove {path}");
        if (RemoveFailure is { } failure)
        {
            throw failure;
        }

        Removed.Add(path);
        sources.Remove(path);

        return Task.CompletedTask;
    }

    public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
    {
        Patches.Add((path, rtspSourceUrl));

        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("the re-add pass reads the runtime list, not the configuration");

    public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("the re-add pass reads the runtime list, not the configuration");
}
