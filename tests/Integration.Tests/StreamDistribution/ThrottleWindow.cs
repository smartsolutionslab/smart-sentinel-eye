namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

internal static class ThrottleWindow
{
    /// <summary>Sends until the fixed window refuses a request, and fails if it never does.</summary>
    public static async Task DriveUntilRefusedAsync(int permitLimit, Func<Task<HttpStatusCode>> send)
    {
        // One boundary inside the run restores the permits, so permitLimit + 1 sends can all be admitted.
        var bound = (2 * permitLimit) + 1;

        for (var attempt = 0; attempt < bound; attempt++)
        {
            if (await send() == HttpStatusCode.TooManyRequests)
            {
                return;
            }
        }

        Assert.Fail($"the window never refused after {bound} requests — is another limiter configuration live?");
    }
}
