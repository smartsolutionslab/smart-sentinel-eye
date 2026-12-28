using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

internal static class RequestLogTargets
{
    private static readonly HashSet<string> Loopback =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "localhost",
        "127.0.0.1",
        "[::1]",
        "::1",
    ];

    // The port changes every run, so an authority no resource owns is written as its host alone.
    internal static string Resolve(
        DistributedApplicationModel? model,
        Uri uri)
    {
        Ensure.That(uri).IsNotNull();

        if (model is null || !Loopback.Contains(uri.Host))
        {
            return uri.Host;
        }

        var owner = model.Resources.FirstOrDefault(resource => resource.Annotations
            .OfType<EndpointAnnotation>()
            .Any(endpoint => endpoint.AllocatedEndpoint?.Port == uri.Port));

        return owner?.Name ?? uri.Host;
    }
}
