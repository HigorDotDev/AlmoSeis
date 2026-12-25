using Deliverei.Infrastructure.Persistence;

namespace Deliverei.Infrastructure.Retention;

/// Anonimização de um estabelecimento cancelado há 90 dias (ADR-0024 item 4). Cada módulo apaga os dados pessoais das
/// próprias tabelas; o `TenantRetentionJob` chama todos na mesma transação. Em SQL e no papel de plataforma (e não pelos
/// agregados): o estabelecimento não tem mais aparelho para receber o feed, e são todos os pedidos de uma vez. Valores,
/// datas e quantidades não mudam.
public interface ITenantEraser
{
    Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken);
}
