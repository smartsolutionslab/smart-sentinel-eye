using JasperFx;
using JasperFx.CodeGeneration;
using Wolverine.Attributes;
using Wolverine.Configuration;
using Wolverine.Persistence.Sagas;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// Wolverine's <c>AutoApplyTransactions</c> with exceptions. Its own opt-out is an attribute on the
/// handler, and Application code stays Wolverine-free.
/// </summary>
internal sealed class AutoTransactionsExceptFor(IReadOnlyCollection<Type> messageTypes) : IHandlerPolicy
{
    public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
    {
        var persistence = rules.PersistenceProviders();

        var transactional = chains.Where(chain =>
            !messageTypes.Contains(chain.MessageType)
            && persistence.Any(provider => provider.CanApply(chain, container)));

        foreach (var chain in transactional)
        {
            new TransactionalAttribute().Modify(chain, rules, container);
        }
    }
}
