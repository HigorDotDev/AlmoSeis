using System.Security.Cryptography;
using System.Text;
using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// Confere o código de entrega do pedido do site (ADR-0067 itens 7 a 11), no `PATCH /fulfillment` e no `/deliveries`.
internal sealed class DeliveryCodeGate(AppDbContext db, IDeliveryCodePolicy policy, IPermissionChecker permissions, IAuditWriter audit)
{
    public const int MaxAttempts = 5;

    /// Recusa que **grava** (o contador de erros): volta como valor, para a transação confirmar.
    public sealed record Refusal(ErrorCode Code, IReadOnlyDictionary<string, object?>? Extensions = null)
    {
        public AuthOutcome<T> As<T>()
            where T : class => AuthOutcome<T>.Failure(Code.Code, Extensions);
    }

    /// Antes de ler o pedido: palpites simultâneos entram em fila, e cada um vê o contador do anterior.
    public Task LockAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM orders WHERE id = {orderId} FOR UPDATE", cancellationToken);

    public async Task<bool> IsRequiredAsync(Order order, CancellationToken cancellationToken) =>
        order.AwaitsDeliveryCode && await policy.IsRequiredAsync(cancellationToken);

    /// Nulo = pode concluir. Só quando o pedido saiu para entrega; fora disso, quem recusa é a transição.
    public async Task<Refusal?> CheckAsync(Order order, string? code, string? skipReason, CancellationToken cancellationToken)
    {
        if (order.FulfillmentStatus != FulfillmentStatus.OutForDelivery || !await IsRequiredAsync(order, cancellationToken))
        {
            return null;
        }

        if (skipReason is not null)
        {
            if (!permissions.Has(Permissions.Deliveries.SkipCode))
            {
                throw new BusinessException(
                    ErrorCodes.PermissionDenied,
                    extensions: new Dictionary<string, object?> { ["permission"] = Permissions.Deliveries.SkipCode });
            }

            audit.Add("DeliveryCodeSkipped", order.SyncEntityType, order.Id, order.Id, after: new { reason = skipReason.Trim() });
            return null;
        }

        if (order.DeliveryCodeAttempts >= MaxAttempts)
        {
            return new Refusal(ErrorCodes.DeliveryCodeLocked);
        }

        if (code is null)
        {
            return new Refusal(ErrorCodes.DeliveryCodeRequired);
        }

        if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(order.DeliveryCode!)))
        {
            return null;
        }

        var attempts = order.DeliveryCodeAttempts + 1;
        await db.Database.ExecuteSqlAsync($"UPDATE orders SET delivery_code_attempts = {attempts} WHERE id = {order.Id}", cancellationToken);
        if (attempts < MaxAttempts)
        {
            return new Refusal(ErrorCodes.DeliveryCodeInvalid, new Dictionary<string, object?> { ["attemptsLeft"] = MaxAttempts - attempts });
        }

        audit.Add("DeliveryCodeLocked", order.SyncEntityType, order.Id, order.Id, after: new { attempts });
        return new Refusal(ErrorCodes.DeliveryCodeLocked);
    }
}
