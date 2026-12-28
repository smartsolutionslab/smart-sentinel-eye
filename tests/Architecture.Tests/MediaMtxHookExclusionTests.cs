using System.Text.RegularExpressions;

namespace SmartSentinelEye.Architecture.Tests;

public partial class MediaMtxHookExclusionTests
{
    [Fact]
    public void Only_metrics_skips_the_auth_hook()
    {
        var exclusions = ExclusionList().Match(MediaMtxConfiguration()).Groups["action"].Captures
            .Select(capture => capture.Value);

        exclusions.ShouldBe(["metrics"], "MediaMTX admits an excluded action before it asks the hook");
    }

    [Fact]
    public void Pprof_is_not_turned_on() =>
        PprofTurnedOn().IsMatch(MediaMtxConfiguration()).ShouldBeFalse();

    // The snapshot is compared with the composed model by AppHostCompositionCharacterisationTests.
    [Fact]
    public void The_published_media_server_exposes_neither_its_api_nor_metrics_nor_pprof()
    {
        var endpoints = PublishedMediaMtx().Split('\n').Where(line => line.Contains("EndpointAnnotation", StringComparison.Ordinal)).ToList();

        endpoints.Count(line => line.Contains("TargetPort=9997,", StringComparison.Ordinal)).ShouldBe(1);
        endpoints.Count(line => line.Contains("TargetPort=9998,", StringComparison.Ordinal)).ShouldBe(1);
        endpoints.ShouldNotContain(line => line.Contains("TargetPort=9999,", StringComparison.Ordinal));
        endpoints.ShouldAllBe(line => line.Contains("IsExternal=False", StringComparison.Ordinal));
    }

    private static string MediaMtxConfiguration() =>
        Read("src", "AppHost", "Resources", "mediamtx.yml");

    private static string PublishedMediaMtx() =>
        Read("tests", "Integration.Tests", "AppHostComposition", "Publish.snapshot.txt")
            .Split("\nresource ")
            .Single(resource => resource.StartsWith("mediamtx :", StringComparison.Ordinal));

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([RepositorySource.Root().FullName, .. path]));

    [GeneratedRegex(@"^authHTTPExclude:[ \t]*\r?\n(?:[ \t]*-[ \t]*action:[ \t]*(?<action>\w+)[ \t]*\r?\n)+", RegexOptions.Multiline)]
    private static partial Regex ExclusionList();

    [GeneratedRegex(@"^pprof:[ \t]*(?:yes|true|on)\b", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex PprofTurnedOn();
}
