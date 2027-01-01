using SmartSentinelEye.Identity.Application.WebhookIntegrations;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Tests.Fakes;

/// <summary>
/// Stands in for <see cref="IWebhookIntegrationStatusLookup"/> (spec 318).
/// Defaults to <see cref="WebhookIntegrationStatus.Active"/>, so every
/// existing construction site of <c>RotateWebhookClientCommandHandler</c>
/// keeps rotating exactly as it does today unless a test sets
/// <see cref="Status"/> explicitly.
///
/// <para>
/// The create branch's own TOCTOU fix calls this lookup <b>twice</b> — once
/// pre-flight, once after its own commit — and a single fixed
/// <see cref="Status"/> cannot express "first call Active, second call
/// Revoked", so none of that race path was actually exercised at the unit
/// level. <see cref="EnqueueStatuses"/> lets a test queue one answer per
/// call; once the queue runs out, every further call repeats the last
/// dequeued value (falling back to <see cref="Status"/> if nothing was ever
/// queued, so every pre-existing single-status test is unaffected).
/// </para>
/// </summary>
public sealed class FakeWebhookIntegrationStatusLookup : IWebhookIntegrationStatusLookup
{
    private readonly Queue<WebhookIntegrationStatus> queued = [];
    private WebhookIntegrationStatus? lastDequeued;

    public WebhookIntegrationStatus Status { get; set; } = WebhookIntegrationStatus.Active;

    public Option<WebhookIntegrationIdentifier> Live { get; set; }

    public bool NameWasReleased { get; set; }

    /// <summary>Runs before every answer, with the number of the call, so a test can move the name on between two.</summary>
    public Action<int>? BeforeAnswer { get; set; }

    public List<(FabIdentifier Fab, string IntegrationName)> Calls { get; } = [];

    /// <summary>
    /// Queues the answers successive <see cref="GetStatusAsync"/> calls return,
    /// in order — e.g. <c>EnqueueStatuses(Active, Revoked)</c> for "the
    /// pre-flight check passes, the post-commit re-check finds the race".
    /// </summary>
    public void EnqueueStatuses(params WebhookIntegrationStatus[] statuses)
    {
        foreach (var status in statuses)
        {
            queued.Enqueue(status);
        }
    }

    public Task<WebhookIntegrationLookupResult> GetStatusAsync(
        FabIdentifier fab, string integrationName, CancellationToken cancellationToken)
    {
        Calls.Add((fab, integrationName));
        BeforeAnswer?.Invoke(Calls.Count);

        if (queued.Count > 0)
        {
            lastDequeued = queued.Dequeue();
        }

        return Task.FromResult(new WebhookIntegrationLookupResult(lastDequeued ?? Status)
        {
            Live = Live,
            NameWasReleased = NameWasReleased,
        });
    }
}
