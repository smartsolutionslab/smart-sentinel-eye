using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.StreamDistribution.Infrastructure;

/// <summary>
/// ADR-0196: an address change that loses the save to the health sweep is retried on freshly loaded state. Safe only
/// because <c>Stream.RepointTo</c> ignores a change older than the one recorded.
/// </summary>
public sealed class RepointStreamFailurePolicy : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        var chain = chains.FirstOrDefault(candidate => candidate.MessageType == typeof(CameraAddressChangedV1));

        chain?.OnException<DbUpdateConcurrencyException>()
            .RetryWithCooldown(
                TimeSpan.FromMilliseconds(100),
                TimeSpan.FromMilliseconds(500),
                TimeSpan.FromSeconds(2));
    }
}
