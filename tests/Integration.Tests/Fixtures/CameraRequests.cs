using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

internal static class CameraRequests
{
    /// <summary>
    /// Sends the registration and returns the response unchecked: each call site
    /// asserts the outcome it is about, and sets its own headers by sending its own request.
    /// </summary>
    internal static Task<HttpResponseMessage> RegisterAsync(
        HttpClient client,
        RegisterCameraBody body,
        string path,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(path, body, cancellationToken);
}
