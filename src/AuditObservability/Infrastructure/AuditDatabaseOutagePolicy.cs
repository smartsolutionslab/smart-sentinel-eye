using JasperFx;
using JasperFx.CodeGeneration;
using Npgsql;
using SmartSentinelEye.Shared.Contracts;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.AuditObservability.Infrastructure;

/// <summary>
/// A brief loss of the database must not cost audit rows: Wolverine dead-letters a message on its first failure.
/// Safe to repeat, because the insert ignores a row it already has. The delays cover about 51 seconds.
/// </summary>
public sealed class AuditDatabaseOutagePolicy : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        foreach (var chain in chains.Where(chain => chain.MessageType.IsAssignableTo(typeof(IIntegrationEvent))))
        {
            chain.OnException(IsOutage, "the database is briefly unavailable")
                .RetryWithCooldown(
                    TimeSpan.FromMilliseconds(250),
                    TimeSpan.FromSeconds(1),
                    TimeSpan.FromSeconds(5),
                    TimeSpan.FromSeconds(15),
                    TimeSpan.FromSeconds(30));
        }
    }

    // EF wraps a transient failure, and a connection cut inside a transaction surfaces as the disposed transaction.
    private static bool IsOutage(Exception exception) =>
        exception is NpgsqlException { IsTransient: true }
            or ObjectDisposedException { ObjectName: nameof(NpgsqlTransaction) }
        || (exception.InnerException is { } inner && IsOutage(inner));
}
