using SmartSentinelEye.Integration.Tests.Builders.Identity;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

internal static class IdentityRequests
{
    /// <summary>
    /// Sends the enrolment and returns the response unchecked: the eight copies this
    /// replaces check it in different ways, so each call site asserts the outcome it is about.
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
}
