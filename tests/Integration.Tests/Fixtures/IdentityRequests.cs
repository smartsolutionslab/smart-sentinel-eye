using SmartSentinelEye.Integration.Tests.Builders.Identity;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

internal static class IdentityRequests
{
    /// <summary>
    /// Sends the enrolment and returns the response unchecked: each call site asserts the
    /// outcome it is about.
    /// </summary>
    internal static Task<HttpResponseMessage> EnrollKioskAsync(
        HttpClient identity,
        string name,
        string fab,
        CancellationToken cancellationToken)
    {
        var body = new EnrollKioskBodyBuilder().WithName(name).Build();

        return identity.PostAsJsonAsync($"/kiosks/enroll?fabId={fab}", body, cancellationToken);
    }

    /// <summary>
    /// Sends the registration, with the key header only when a key is given, and returns the response
    /// unchecked: each call site asserts the outcome it is about.
    /// </summary>
    internal static async Task<HttpResponseMessage> RegisterDeviceAsync(
        HttpClient identity,
        RegisterDeviceBody body,
        string fab,
        string? key,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"/devices/register?fabId={fab}")
        {
            Content = JsonContent.Create(body),
        };
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return await identity.SendAsync(request, cancellationToken);
    }
}
