using System.Text.Json;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Realtime;
using Deliverei.Infrastructure.Storage;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Identity.Domain;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Deliverei.Modules.Identity.Application;

/// POST /tenant/images/upload (ADR-0063). Nada é gravado aqui: o app envia o arquivo e depois grava a chave no PATCH.
internal sealed class RequestTenantImageUploadHandler(ITenantContext tenant, IObjectStorage storage, TimeProvider time)
    : ICommandHandler<RequestTenantImageUploadCommand, TenantImageUploadDto>
{
    public Task<TenantImageUploadDto> HandleAsync(RequestTenantImageUploadCommand command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var kind = request.Kind ?? throw BusinessException.Validation("kind", "Diga qual imagem: BANNER, PROFILE ou LOGO.");
        ImageRules.EnsureAllowed(request.ContentType, request.SizeBytes, "contentType", "sizeBytes");

        var key = ImageRules.NewKey(TenantImageKeys.Prefix(tenant.TenantId!.Value, kind), request.ContentType!, time.GetUtcNow());
        var upload = storage.CreateUploadUrl(key, request.ContentType!);
        return Task.FromResult(new TenantImageUploadDto(upload.Url, upload.Method, upload.Headers, key, upload.ExpiresAt));
    }
}

internal static class TenantBranding
{
    public static TenantBrandingDto Urls(Tenant t, IObjectStorage storage) =>
        new(storage.PublicUrl(t.BannerImageKey), storage.PublicUrl(t.ProfileImageKey), storage.PublicUrl(t.LogoImageKey));

    /// A chave nova precisa ser deste estabelecimento, deste uso, e já estar no bucket.
    public static async Task EnsureKeyAsync(
        IObjectStorage storage, Guid tenantId, TenantImageKind kind, string field, Optional<string?> change, string? current, CancellationToken cancellationToken)
    {
        if (change is not { HasValue: true, Value: { } key } || key == current)
        {
            return;
        }

        if (!TenantImageKeys.Belongs(key, tenantId, kind))
        {
            throw BusinessException.Validation(field, "A imagem não pertence a este estabelecimento.");
        }

        await ImageRules.EnsureUploadedAsync(storage, key, field, "Envie a imagem antes de gravá-la.", cancellationToken);
    }
}

internal sealed class TenantBrandingReader(AppDbContext db, ITenantContext tenant, IObjectStorage storage) : ITenantBrandingReader
{
    public async Task<TenantBrandingDto> GetAsync(CancellationToken cancellationToken) =>
        TenantBranding.Urls(await db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenant.TenantId, cancellationToken), storage);
}

/// TenantImageDiscarded → mensagem interna do outbox (não vai para o SignalR).
internal sealed class TenantImageDiscardedMapper(ITenantContext tenant) : IntegrationEventMapper<TenantImageDiscarded>
{
    public const string EventTypeName = "TenantImageDiscarded";

    protected override IEnumerable<IntegrationEnvelope> Map(TenantImageDiscarded e)
    {
        yield return new IntegrationEnvelope(EventTypeName, "TENANT", e.TenantId, tenant.EmployeeId, new { storageKey = e.StorageKey });
    }
}

/// Apaga no R2 a imagem trocada ou removida. Só aceita chaves de personalização do próprio tenant.
internal sealed class TenantImageCleanup(IObjectStorage storage, ILogger<TenantImageCleanup> logger) : IOutboxConsumer
{
    public string EventType => TenantImageDiscardedMapper.EventTypeName;

    public async Task HandleAsync(Guid tenantId, JsonElement envelope, CancellationToken cancellationToken)
    {
        var key = envelope.GetProperty("data").GetProperty("storageKey").GetString();
        if (key is null || !key.StartsWith(TenantImageKeys.Root(tenantId), StringComparison.Ordinal))
        {
            logger.LogWarning("Imagem descartada fora do prefixo do estabelecimento {TenantId}: nada apagado.", tenantId);
            return;
        }

        if (storage.IsConfigured)
        {
            await storage.DeleteAsync(key, cancellationToken);
        }
    }
}
