using Deliverei.Modules.Identity.Contracts;
using Deliverei.SharedKernel.Domain;

namespace Deliverei.Modules.Identity.Domain;

/// Imagem do estabelecimento que deixou de ser usada (ADR-0063): o arquivo é apagado depois do commit, pelo outbox.
internal sealed record TenantImageDiscarded(Guid TenantId, string StorageKey, DateTimeOffset OccurredAt) : IDomainEvent;

/// Chaves no R2: `t/{tenant}/b/{tipo}-…`. O prefixo confere que a imagem é deste estabelecimento e deste uso.
internal static class TenantImageKeys
{
    public static string Root(Guid tenantId) => $"t/{tenantId}/b/";

    public static string Prefix(Guid tenantId, TenantImageKind kind) => Root(tenantId) + kind.ToString().ToLowerInvariant();

    public static bool Belongs(string key, Guid tenantId, TenantImageKind kind) =>
        key.StartsWith(Prefix(tenantId, kind) + "-", StringComparison.Ordinal);
}
