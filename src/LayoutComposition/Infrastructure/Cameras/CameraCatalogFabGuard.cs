using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Polly;
using SmartSentinelEye.LayoutComposition.Application.Tiles;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Cameras;

/// <summary>
/// Asks CameraCatalog which cameras are in a fab, over its published HTTP API
/// (spec 017 FR-014). The first synchronous cross-context call this context
/// makes — plan.md §III records it as a bounded exception.
///
/// <para>
/// It carries <b>the caller's own bearer token</b>, forwarded from the
/// incoming request, and narrows the listing to the layout's fab. That is what
/// keeps this a smaller exception than ADR-0116's: no service account exists
/// for it, and it can see exactly what the operator can already see and
/// nothing more. It also reuses CameraCatalog's own fab scoping rather than
/// re-implementing a rule another context owns.
/// </para>
///
/// <para>
/// The token is read from the incoming request rather than threaded through the
/// command, because a credential has no business in the Application layer.
/// Framework coupling belongs in the adapter — and specifically in
/// <see cref="CallerTokenForwardingHandler"/>, which is the adapter's adapter:
/// this class knows there is an authorised caller, not how the authorisation
/// travels.
/// </para>
/// </summary>
public sealed class CameraCatalogFabGuard(HttpClient httpClient, ILogger<CameraCatalogFabGuard> logger) : ICameraFabGuard
{
    private const int PageSize = 200;

    public async Task<Option<IReadOnlyList<CameraIdentifier>>> CamerasOutsideFabAsync(
        FabIdentifier fab,
        IReadOnlyList<CameraIdentifier> cameras,
        CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(cameras).IsNotNull();

        if (cameras.Count == 0)
        {
            return Answer([]);
        }

        HashSet<Guid> inFab = [];
        try
        {
            var pages = await ReadCamerasInFabAsync(fab, inFab, cancellationToken);

            // A camera retired between two pages moves the later rows up, past the next offset, so a miss is read twice.
            if (pages > 1 && cameras.Any(camera => !inFab.Contains(camera.Value)))
            {
                await ReadCamerasInFabAsync(fab, inFab, cancellationToken);
            }
        }
        catch (Exception ex) when (IsNoAnswer(ex))
        {
            logger.CameraCatalogGaveNoAnswer(ex, fab);
            return Option<IReadOnlyList<CameraIdentifier>>.None;
        }

        // Unknown and other-fab land here together, by construction (FR-015).
        return Answer([.. cameras.Where(camera => !inFab.Contains(camera.Value)).Distinct()]);
    }

    // ExecutionRejectedException is how the resilience handler reports a timeout or an open circuit. Any other
    // refusal, a 403 for one, would be the same after a retry and is not an outage.
    private static bool IsNoAnswer(Exception exception) => exception switch
    {
        ExecutionRejectedException => true,
        HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } => true,
        HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => true,
        _ => false,
    };

    private static Option<IReadOnlyList<CameraIdentifier>> Answer(IReadOnlyList<CameraIdentifier> outside) =>
        Option<IReadOnlyList<CameraIdentifier>>.Some(outside);

    private async Task<int> ReadCamerasInFabAsync(
        FabIdentifier fab,
        HashSet<Guid> identifiers,
        CancellationToken cancellationToken)
    {
        var pages = 0;
        int fetched;
        do
        {
            using var response = await httpClient.GetAsync(
                $"/cameras?fabId={fab.Value}&offset={pages * PageSize}&limit={PageSize}", cancellationToken);
            response.EnsureSuccessStatusCode();

            var page = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var items = page.GetProperty("items");

            foreach (var row in items.EnumerateArray())
            {
                identifiers.Add(row.GetProperty("cameraIdentifier").GetGuid());
            }

            fetched = items.GetArrayLength();
            pages++;
        }
        while (fetched == PageSize);

        return pages;
    }
}
