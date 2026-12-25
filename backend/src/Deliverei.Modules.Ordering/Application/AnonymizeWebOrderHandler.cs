using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// Anonimização de um pedido da página que não virou venda (ADR-0052 item 3), no contexto do tenant, pelo job de retenção.
internal sealed record AnonymizeWebOrderCommand(Guid OrderId);

internal sealed class AnonymizeWebOrderHandler(AppDbContext db, IAuditWriter audit, TimeProvider time) : ICommandHandler<AnonymizeWebOrderCommand, bool>
{
    public async Task<bool> HandleAsync(AnonymizeWebOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadAsync(db, command.OrderId, cancellationToken);
        if (!order.AnonymizeNotAccepted(time.GetUtcNow()))
        {
            return false;
        }

        audit.Add("WebOrderAnonymized", order.SyncEntityType, order.Id, order.Id,
            after: new { acceptanceStatus = UpperSnakeEnumConverter<AcceptanceStatus>.ToText(order.AcceptanceStatus) },
            origin: AuditOrigins.System);
        return true;
    }
}
