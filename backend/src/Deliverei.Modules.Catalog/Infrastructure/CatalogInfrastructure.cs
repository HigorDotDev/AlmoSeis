using Microsoft.Extensions.Logging;
using Deliverei.Infrastructure.Realtime;
using System.Text.Json;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Storage;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Catalog.Application;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Catalog.Infrastructure;

/// Mapeamento de 05 §5.5.
internal sealed class CatalogModelConfiguration : IModuleModelConfiguration
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(b =>
        {
            b.ToTable("products");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(80);
            b.Property(x => x.Description).HasMaxLength(300);
            b.Property(x => x.Category).HasMaxLength(40);
            b.Property(x => x.ImageStorageKey).HasMaxLength(200);
        });

        modelBuilder.Entity<MarmitaSize>(b =>
        {
            b.ToTable("marmita_sizes");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(20);
        });

        FixedMenuModel.Configure(modelBuilder);
    }
}

internal sealed class CatalogReader(AppDbContext db, IObjectStorage storage) : ICatalogReader
{
    public async Task<IReadOnlyDictionary<Guid, CatalogProduct>> GetProductsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, CatalogProduct>();
        }

        var rows = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToListAsync(cancellationToken);
        return rows.ToDictionary(
            p => p.Id,
            p => new CatalogProduct(
                p.Id, p.Kind, p.Name, p.Description, p.DefaultPrice, p.RequiresPreparation,
                storage.PublicUrl(p.ImageStorageKey), p.IsActive, p.IsAvailable, p.IsVisibleOnPage, p.SitePrice));
    }

    public async Task<IReadOnlyList<CatalogProduct>> ListActiveAsync(IReadOnlyCollection<ProductKind> kinds, CancellationToken cancellationToken)
    {
        var rows = await db.Set<Product>().AsNoTracking()
            .Where(p => p.IsActive && kinds.Contains(p.Kind))
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(p => new CatalogProduct(
                p.Id, p.Kind, p.Name, p.Description, p.DefaultPrice, p.RequiresPreparation,
                storage.PublicUrl(p.ImageStorageKey), p.IsActive, p.IsAvailable, p.IsVisibleOnPage, p.SitePrice))
            .ToList();
    }

    public async Task<IReadOnlyList<CatalogMarmitaSize>> ListActiveMarmitaSizesAsync(CancellationToken cancellationToken) =>
        await db.Set<MarmitaSize>().AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .Select(s => new CatalogMarmitaSize(s.Id, s.Name, s.Price, s.IsActive, s.SortOrder, s.SellsOnSite, s.SitePrice))
            .ToListAsync(cancellationToken);

    public async Task<CatalogMarmitaSize?> GetMarmitaSizeAsync(Guid marmitaSizeId, CancellationToken cancellationToken) =>
        await db.Set<MarmitaSize>().AsNoTracking()
            .Where(s => s.Id == marmitaSizeId)
            .Select(s => new CatalogMarmitaSize(s.Id, s.Name, s.Price, s.IsActive, s.SortOrder, s.SellsOnSite, s.SitePrice))
            .SingleOrDefaultAsync(cancellationToken);
}

/// CatalogChanged → `CatalogUpdated` (06 §6.14).
internal sealed class CatalogChangedMapper(ITenantContext tenant) : IntegrationEventMapper<CatalogChanged>
{
    protected override IEnumerable<IntegrationEnvelope> Map(CatalogChanged domainEvent)
    {
        yield return new IntegrationEnvelope(
            "CatalogUpdated", domainEvent.EntityType, domainEvent.EntityId, tenant.EmployeeId, new { entityType = domainEvent.EntityType });
    }
}

/// ProductImageDiscarded → mensagem interna do outbox (não vai para o SignalR).
internal sealed class ProductImageDiscardedMapper(ITenantContext tenant) : IntegrationEventMapper<ProductImageDiscarded>
{
    public const string EventTypeName = "ProductImageDiscarded";

    protected override IEnumerable<IntegrationEnvelope> Map(ProductImageDiscarded e)
    {
        yield return new IntegrationEnvelope(EventTypeName, "PRODUCT", e.ProductId, tenant.EmployeeId, new { storageKey = e.StorageKey });
    }
}

/// Apaga no R2 a imagem que o produto deixou de usar. Só aceita chaves do próprio produto e tenant
/// (`t/{tenant}/p/{produto}-*`): o envelope nunca apaga outra coisa.
internal sealed class ProductImageCleanup(IObjectStorage storage, ILogger<ProductImageCleanup> logger) : IOutboxConsumer
{
    public string EventType => ProductImageDiscardedMapper.EventTypeName;

    public async Task HandleAsync(Guid tenantId, JsonElement envelope, CancellationToken cancellationToken)
    {
        var productId = envelope.GetProperty("entityId").GetGuid();
        var key = envelope.GetProperty("data").GetProperty("storageKey").GetString();
        if (StarterCatalog.IsBankPhoto(key))
        {
            return; // foto do banco de itens prontos: compartilhada (ADR-0064 item 10)
        }

        if (key is null || !key.StartsWith($"t/{tenantId}/p/{productId}-", StringComparison.Ordinal))
        {
            logger.LogWarning("Imagem descartada fora do prefixo do produto {ProductId}: nada apagado.", productId);
            return;
        }

        if (!storage.IsConfigured)
        {
            return; // desenvolvimento e testes sem R2
        }

        await storage.DeleteAsync(key, cancellationToken);
    }
}
