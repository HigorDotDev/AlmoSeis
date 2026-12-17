using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Concurrency;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Catalog.Domain;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Catalog.Application;

internal sealed class CreateMarmitaSizeHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IAuditWriter audit,
    TimeProvider time) : ICommandHandler<CreateMarmitaSizeCommand, MarmitaSizeDto>
{
    public async Task<MarmitaSizeDto> HandleAsync(CreateMarmitaSizeCommand command, CancellationToken cancellationToken)
    {
        await MarmitaSizeRules.EnsureNameAvailableAsync(db, command.Name, exceptId: null, cancellationToken);

        var size = MarmitaSize.Create(
            ids.New(), tenant.TenantId!.Value, command.Name, command.Price, command.SortOrder, time.GetUtcNow(), command.SellsOnSite, command.SitePrice);
        db.Add(size);

        audit.Add("MarmitaSizeCreated", size.SyncEntityType, size.Id, after: MarmitaSizeRules.AuditView(size));
        return MarmitaSizeRules.ToDto(size);
    }
}

internal sealed class UpdateMarmitaSizeHandler(
    AppDbContext db,
    IConcurrencyContext concurrency,
    IAuditWriter audit,
    TimeProvider time) : ICommandHandler<UpdateMarmitaSizeCommand, MarmitaSizeDto>
{
    public async Task<MarmitaSizeDto> HandleAsync(UpdateMarmitaSizeCommand command, CancellationToken cancellationToken)
    {
        var size = await db.Set<MarmitaSize>().SingleOrDefaultAsync(s => s.Id == command.MarmitaSizeId, cancellationToken)
            ?? throw new NotFoundException("MARMITA_SIZE", command.MarmitaSizeId);
        size.EnsureVersion(concurrency.ExpectedVersion);

        var changes = command.Changes;
        var finalName = changes.Name.GetValueOr(size.Name);
        if (changes.IsActive.GetValueOr(size.IsActive)
            && (!string.Equals(finalName.Trim(), size.Name, StringComparison.OrdinalIgnoreCase) || !size.IsActive))
        {
            await MarmitaSizeRules.EnsureNameAvailableAsync(db, finalName, size.Id, cancellationToken);
        }

        var before = MarmitaSizeRules.AuditView(size);
        size.Apply(changes.Name, changes.Price, changes.SortOrder, changes.IsActive, time.GetUtcNow(), changes.SellsOnSite, changes.SitePrice);

        if (db.Entry(size).State == EntityState.Modified)
        {
            audit.Add("MarmitaSizeUpdated", size.SyncEntityType, size.Id, before: before, after: MarmitaSizeRules.AuditView(size));
        }

        return MarmitaSizeRules.ToDto(size);
    }
}

/// Sem o módulo `MARMITA`, lista vazia (ADR-0054 item 14).
internal sealed class ListMarmitaSizesQueryHandler(AppDbContext db, ITenantModules modules) : IQueryHandler<ListMarmitaSizesQuery, ItemsDto<MarmitaSizeDto>>
{
    public async Task<ItemsDto<MarmitaSizeDto>> HandleAsync(ListMarmitaSizesQuery query, CancellationToken cancellationToken)
    {
        if (!await modules.HasAsync(TenantModule.Marmita, cancellationToken))
        {
            return new ItemsDto<MarmitaSizeDto>([]);
        }

        var sizes = db.Set<MarmitaSize>().AsNoTracking();
        if (!query.IncludeInactive)
        {
            sizes = sizes.Where(s => s.IsActive);
        }

        var rows = await sizes.OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(cancellationToken);
        return new ItemsDto<MarmitaSizeDto>(rows.Select(MarmitaSizeRules.ToDto).ToList());
    }
}

/// `current` do 409 de PATCH /marmita-sizes/{id}.
internal sealed class MarmitaSizeCurrentReader(AppDbContext db) : ICurrentResourceReader
{
    public string EntityType => "MARMITA_SIZE";

    public async Task<IVersionedDto?> ReadAsync(Guid entityId, CancellationToken cancellationToken)
    {
        var size = await db.Set<MarmitaSize>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == entityId, cancellationToken);
        return size is null ? null : MarmitaSizeRules.ToDto(size);
    }
}

internal static class MarmitaSizeRules
{
    /// ux_marmita_sizes_active_name (05 §5.5).
    public static async Task EnsureNameAvailableAsync(AppDbContext db, string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        var normalized = name.Trim().ToLowerInvariant();
        if (await db.Set<MarmitaSize>().AnyAsync(s => s.IsActive && s.Name.ToLower() == normalized && s.Id != exceptId, cancellationToken))
        {
            throw BusinessException.Validation("name", "Já existe um tamanho ativo com este nome.");
        }
    }

    public static MarmitaSizeDto ToDto(MarmitaSize s) => new(s.Id, s.Version, s.Name, s.Price, s.SortOrder, s.IsActive, s.SellsOnSite, s.SitePrice);

    public static object AuditView(MarmitaSize s) =>
        new { s.Name, price = s.Price.ToString(), s.SortOrder, s.IsActive, s.SellsOnSite, sitePrice = s.SitePrice?.ToString() };
}
