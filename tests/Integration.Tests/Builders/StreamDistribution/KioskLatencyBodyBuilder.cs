namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

internal sealed class KioskLatencyBodyBuilder
{
    private string? measurement;
    private Guid? camera;
    private double? elapsedMilliseconds;

    public KioskLatencyBodyBuilder WithMeasurement(string measurement) { this.measurement = measurement; return this; }

    public KioskLatencyBodyBuilder WithCamera(Guid camera) { this.camera = camera; return this; }

    public KioskLatencyBodyBuilder WithElapsedMilliseconds(double elapsedMilliseconds) { this.elapsedMilliseconds = elapsedMilliseconds; return this; }

    public KioskLatencyBody Build() => new(measurement, camera, elapsedMilliseconds);
}
