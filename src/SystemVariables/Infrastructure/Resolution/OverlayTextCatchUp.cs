using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Resolution;

public sealed class OverlayTextCatchUp(IServiceScopeFactory scopes) : IOverlayTextCatchUp
{
    public async Task PushAsync(Guid overlay, UnpushedChange change, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var dbContext = services.GetRequiredService<SystemVariablesDbContext>();

        // The commit below ends the transaction, as it does for a variable change.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await services.GetRequiredService<OverlayTextRefresher>().RefreshAsync(overlay, change, cancellationToken);
        await services.GetRequiredService<ITransactionalCommit>().CommitAsync(cancellationToken);
    }
}
