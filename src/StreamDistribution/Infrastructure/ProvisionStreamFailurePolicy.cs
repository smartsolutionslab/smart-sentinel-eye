using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.StreamDistribution.Infrastructure;

/// <summary>
/// ADR-0208: a registration that loses its insert to a later event of the same camera is retried, and handles that
/// event's row like any existing one. No other failure is retried.
/// </summary>
public sealed class ProvisionStreamFailurePolicy : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        var chain = chains.FirstOrDefault(candidate => candidate.MessageType == typeof(CameraRegisteredV1));

        chain?.OnException<DbUpdateException>(LostStreamInsert.Matches)
            .RetryWithCooldown(
                TimeSpan.FromMilliseconds(100),
                TimeSpan.FromMilliseconds(500),
                TimeSpan.FromSeconds(2));
    }
}
