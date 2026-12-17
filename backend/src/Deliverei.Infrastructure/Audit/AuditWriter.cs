using System.Diagnostics;
using System.Text.Json;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Persistence.Entities;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.SharedKernel.Application;

namespace Deliverei.Infrastructure.Audit;

public static class AuditOrigins
{
    public const string App = "APP";
    public const string PlatformAdmin = "PLATFORM_ADMIN";
    public const string System = "SYSTEM";
    public const string BillingWebhook = "BILLING_WEBHOOK";

    /// Ação do cliente pela página de pedidos (ADR-0046 item 24): sem ator.
    public const string Web = "WEB";
}

/// Auditoria explícita de negócio, gravada na mesma transação da operação (ADR-0031).
/// `before`/`after` são objetos escolhidos pelo handler, nunca a entidade inteira, e sem telefone,
/// endereço ou token (ADR-0024).
public interface IAuditWriter
{
    void Add(
        string operationType,
        string entityType,
        Guid entityId,
        Guid? orderId = null,
        object? before = null,
        object? after = null,
        string origin = AuditOrigins.App);
}

internal sealed class AuditWriter(AppDbContext db, ITenantContext tenant, IIdGenerator ids, TimeProvider time) : IAuditWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Add(
        string operationType,
        string entityType,
        Guid entityId,
        Guid? orderId = null,
        object? before = null,
        object? after = null,
        string origin = AuditOrigins.App)
    {
        db.Add(new AuditLog
        {
            Id = ids.New(),
            TenantId = tenant.TenantId,
            Origin = origin,
            ActorUserId = tenant.UserId,
            ActorEmployeeId = tenant.EmployeeId,
            SharedDeviceId = tenant.SharedDeviceId,
            OperationType = operationType,
            EntityType = entityType,
            EntityId = entityId,
            OrderId = orderId,
            Before = before is null ? null : JsonSerializer.Serialize(before, Json),
            After = after is null ? null : JsonSerializer.Serialize(after, Json),
            CorrelationId = Activity.Current?.Id ?? Activity.Current?.TraceId.ToString() ?? ids.New().ToString("N"),
            OccurredAt = time.GetUtcNow(),
        });
    }
}
