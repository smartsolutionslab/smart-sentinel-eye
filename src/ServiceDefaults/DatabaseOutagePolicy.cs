using JasperFx;
using JasperFx.CodeGeneration;
using Npgsql;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// A brief loss of the database must not cost a message: Wolverine dead-letters it on its first failure.
/// Only for messages whose handling may run twice. The delays cover about 51 seconds.
/// </summary>
/// <param name="messageTypes">The messages to try again, by their own type or by one they implement.</param>
public sealed class DatabaseOutagePolicy(params Type[] messageTypes) : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        foreach (var chain in chains.Where(chain => messageTypes.Any(type => chain.MessageType.IsAssignableTo(type))))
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
