using System.Net.Http;

namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>
/// Wraps each request and not a whole write, because the source of the rows fails with the same types.
/// </summary>
internal static class ArchiveStoreRequest
{
    public static async Task<T> SendAsync<T>(Func<Task<T>> request, CancellationToken cancellationToken)
    {
        try
        {
            return await request();
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            throw new ArchiveStoreUnreachableException(exception);
        }
    }

    // The SDK reports a broken connection as an IOException. A cancellation nobody asked for is a timeout.
    private static bool IsUnreachable(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        HttpRequestException or TimeoutException or IOException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };
}
