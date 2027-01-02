using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// The suite starts no dashboard, so nothing receives telemetry. A service that is given the address anyway keeps
/// trying while it stops, for up to 15 seconds, which Aspire does not always wait for.
/// </summary>
internal static class FixtureTelemetry
{
    internal const string ReceiverKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    internal static void LeaveOff(IDistributedApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        foreach (var resource in builder.Resources.Where(resource => resource.HasAnnotationOfType<OtlpExporterAnnotation>()))
        {
            // Last in the list, so it runs after Aspire has set the address.
            resource.Annotations.Add(new EnvironmentCallbackAnnotation(
                context => context.EnvironmentVariables.Remove(ReceiverKey)));
        }
    }
}
