using JasperFx;
using JasperFx.CodeGeneration;
using Npgsql;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Persistence.Durability;
using Wolverine.RDBMS;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.SystemVariables.Infrastructure;

/// <summary>
/// A failed value request is dead-lettered at once: requeued, it could land behind a later rule's request and win.
/// </summary>
public sealed class ValueRequestFailurePolicy : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        var chain = chains.FirstOrDefault(candidate => candidate.MessageType == typeof(SystemVariableValueRequestedV1));

        chain?.OnException(exception => !IsDuplicateDelivery(exception), "every failure except a duplicate delivery")
            .MoveToErrorQueue();
    }

    // A chain's rule wins over Wolverine's own, which discards these two.
    private static bool IsDuplicateDelivery(Exception exception) =>
        exception is DuplicateIncomingEnvelopeException
            or PostgresException { TableName: DatabaseConstants.IncomingTable, SqlState: PostgresErrorCodes.UniqueViolation };
}
