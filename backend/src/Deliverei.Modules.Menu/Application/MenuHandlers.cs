using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Concurrency;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Menu.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using MenuAggregate = Deliverei.Modules.Menu.Domain.Menu;
using MenuItemSpecs = Deliverei.Modules.Menu.Domain.MenuItemSpecs;
using MenuProduct = Deliverei.Modules.Menu.Domain.MenuProduct;

namespace Deliverei.Modules.Menu.Application;

internal sealed class CreateMenuHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    ICatalogReader catalog,
    IAuditWriter audit,
    MenuDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<CreateMenuCommand, MenuDto>
{
    public async Task<MenuDto> HandleAsync(CreateMenuCommand command, CancellationToken cancellationToken)
    {
        await MenuRules.EnsureSlotFreeAsync(db, command.MenuType, command.Kind, command.Date, command.DayOfWeek, cancellationToken);

        var specs = MenuItemSpecs.Build(command.MenuType, command.Items, await MenuRules.ProductsAsync(catalog, command.Items, cancellationToken));
        var menu = MenuAggregate.Create(
            ids.New(), tenant.TenantId!.Value, command.MenuType, command.Kind, command.Date, command.DayOfWeek,
            sourceMenuId: null, tenant.EmployeeId, specs, ids.New, time.GetUtcNow());
        db.Add(menu);

        audit.Add("MenuCreated", menu.SyncEntityType, menu.Id, after: MenuRules.AuditView(menu));
        return await dtos.BuildAsync(menu, cancellationToken);
    }
}

internal sealed class ReplaceMenuItemsHandler(
    AppDbContext db,
    IConcurrencyContext concurrency,
    ICatalogReader catalog,
    IAuditWriter audit,
    IIdGenerator ids,
    MenuDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<ReplaceMenuItemsCommand, MenuDto>
{
    public async Task<MenuDto> HandleAsync(ReplaceMenuItemsCommand command, CancellationToken cancellationToken)
    {
        var menu = await MenuRules.LoadAsync(db, command.MenuId, cancellationToken);
        menu.EnsureVersion(concurrency.ExpectedVersion);

        var items = command.Request.Items;
        var specs = MenuItemSpecs.Build(menu.MenuType, items, await MenuRules.ProductsAsync(catalog, items, cancellationToken));
        var before = MenuRules.AuditView(menu);
        menu.ReplaceItems(specs, ids.New, time.GetUtcNow());

        audit.Add("MenuItemsReplaced", menu.SyncEntityType, menu.Id, before: before, after: MenuRules.AuditView(menu));
        return await dtos.BuildAsync(menu, cancellationToken);
    }
}

internal sealed class UpdateMenuItemHandler(
    AppDbContext db,
    IConcurrencyContext concurrency,
    IAuditWriter audit,
    MenuDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<UpdateMenuItemCommand, MenuDto>
{
    public async Task<MenuDto> HandleAsync(UpdateMenuItemCommand command, CancellationToken cancellationToken)
    {
        var menu = await MenuRules.LoadAsync(db, command.MenuId, cancellationToken);
        menu.EnsureVersion(concurrency.ExpectedVersion);

        var item = menu.Items.SingleOrDefault(i => i.Id == command.ItemId) ?? throw new NotFoundException("MENU_ITEM", command.ItemId);
        var before = new { item.ProductId, item.IsAvailable, pfPrice = item.PfPrice?.ToString() };
        var versionBefore = menu.Version;

        menu.UpdateItem(command.ItemId, command.Changes.IsAvailable, command.Changes.PfPrice, time.GetUtcNow());

        if (menu.Version != versionBefore)
        {
            audit.Add(
                "MenuItemUpdated", menu.SyncEntityType, menu.Id, before: before,
                after: new { item.ProductId, item.IsAvailable, pfPrice = item.PfPrice?.ToString() });
        }

        return await dtos.BuildAsync(menu, cancellationToken);
    }
}

internal sealed class CloneMenuHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    ICatalogReader catalog,
    IAuditWriter audit,
    MenuDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<CloneMenuCommand, MenuDto>
{
    public async Task<MenuDto> HandleAsync(CloneMenuCommand command, CancellationToken cancellationToken)
    {
        var source = await MenuRules.LoadAsync(db, command.MenuId, cancellationToken);
        var request = command.Request;
        await MenuRules.EnsureSlotFreeAsync(db, source.MenuType, request.Kind, request.Date, request.DayOfWeek, cancellationToken);

        // Produto desativado depois do original não volta para a cópia (RN-002.6).
        var products = await catalog.GetProductsAsync(source.Items.Select(i => i.ProductId).ToList(), cancellationToken);
        var clone = source.CloneAs(
            ids.New(), request.Kind, request.Date, request.DayOfWeek, tenant.EmployeeId, ids.New, time.GetUtcNow(),
            keep: item => products.TryGetValue(item.ProductId, out var p) && p.IsActive);
        db.Add(clone);

        audit.Add("MenuCloned", clone.SyncEntityType, clone.Id, after: MenuRules.AuditView(clone));
        return await dtos.BuildAsync(clone, cancellationToken);
    }
}

internal sealed class GetMenuQueryHandler(AppDbContext db, MenuDtoBuilder dtos) : IQueryHandler<GetMenuQuery, MenuDto>
{
    public async Task<MenuDto> HandleAsync(GetMenuQuery query, CancellationToken cancellationToken)
    {
        var menu = await db.Set<MenuAggregate>().AsNoTracking().Include(m => m.Items)
            .SingleOrDefaultAsync(m => m.Id == query.MenuId, cancellationToken)
            ?? throw new NotFoundException("MENU", query.MenuId);
        return await dtos.BuildAsync(menu, cancellationToken);
    }
}

/// Sem o módulo `DAILY_MENU`, lista vazia (ADR-0054 item 14).
internal sealed class ListMenusQueryHandler(AppDbContext db, IEmployeeDirectory employees, ITenantModules modules)
    : IQueryHandler<ListMenusQuery, ItemsDto<MenuSummaryDto>>
{
    private const int MaxItems = 100;

    public async Task<ItemsDto<MenuSummaryDto>> HandleAsync(ListMenusQuery query, CancellationToken cancellationToken)
    {
        if (!await modules.HasAsync(TenantModule.DailyMenu, cancellationToken))
        {
            return new ItemsDto<MenuSummaryDto>([]);
        }

        var menus = db.Set<MenuAggregate>().AsNoTracking();
        if (query.MenuType is { } menuType)
        {
            menus = menus.Where(m => m.MenuType == menuType);
        }

        if (query.Kind is { } kind)
        {
            menus = menus.Where(m => m.Kind == kind);
        }

        if (query.From is { } from)
        {
            menus = menus.Where(m => m.Date >= from);
        }

        if (query.To is { } to)
        {
            menus = menus.Where(m => m.Date <= to);
        }

        var rows = await menus
            .OrderByDescending(m => m.Date).ThenBy(m => m.DayOfWeek).ThenBy(m => m.MenuType)
            .Take(MaxItems)
            .Select(m => new
            {
                m.Id, m.Version, m.MenuType, m.Kind, m.Date, m.DayOfWeek, m.SourceMenuId,
                ItemCount = m.Items.Count, m.CreatedAt, m.CreatedByEmployeeId, m.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var names = await employees.GetDisplayNamesAsync(rows.Where(r => r.CreatedByEmployeeId is not null).Select(r => r.CreatedByEmployeeId!.Value), cancellationToken);
        return new ItemsDto<MenuSummaryDto>(rows
            .Select(r => new MenuSummaryDto(
                r.Id, r.Version, r.MenuType, r.Kind, r.Date, r.DayOfWeek, r.SourceMenuId, r.ItemCount, r.CreatedAt,
                MenuDtoBuilder.Author(r.CreatedByEmployeeId, names), r.UpdatedAt))
            .ToList());
    }
}

/// `current` do 409 das rotas [M] de cardápio.
internal sealed class MenuCurrentReader(IQueryHandler<GetMenuQuery, MenuDto> query) : ICurrentResourceReader
{
    public string EntityType => "MENU";

    public async Task<IVersionedDto?> ReadAsync(Guid entityId, CancellationToken cancellationToken) =>
        await query.HandleAsync(new GetMenuQuery(entityId), cancellationToken);
}

/// Monta o `Menu` de 06 §6.7: nome/descrição/imagem vêm do catálogo, o autor do Identity.
internal sealed class MenuDtoBuilder(ICatalogReader catalog, IEmployeeDirectory employees)
{
    public async Task<MenuDto> BuildAsync(MenuAggregate menu, CancellationToken cancellationToken)
    {
        var products = await catalog.GetProductsAsync(menu.Items.Select(i => i.ProductId).ToList(), cancellationToken);
        var names = menu.CreatedByEmployeeId is { } author
            ? await employees.GetDisplayNamesAsync([author], cancellationToken)
            : new Dictionary<Guid, string>();

        var items = menu.Items
            .OrderBy(i => i.Section).ThenBy(i => i.SortOrder)
            .Select(i =>
            {
                var product = products[i.ProductId];
                return new MenuItemDto(i.Id, i.ProductId, i.Section, product.Name, product.Description, product.ImageUrl, i.PfPrice, i.IsAvailable, i.SortOrder);
            })
            .ToList();

        return new MenuDto(
            menu.Id, menu.Version, menu.MenuType, menu.Kind, menu.Date, menu.DayOfWeek, menu.SourceMenuId, items,
            menu.CreatedAt, Author(menu.CreatedByEmployeeId, names), menu.UpdatedAt);
    }

    public static AuthorDto? Author(Guid? employeeId, IReadOnlyDictionary<Guid, string> names) =>
        employeeId is { } id ? new AuthorDto(id, names.GetValueOrDefault(id, string.Empty)) : null;
}

internal static class MenuRules
{
    public static async Task<MenuAggregate> LoadAsync(AppDbContext db, Guid menuId, CancellationToken cancellationToken) =>
        await db.Set<MenuAggregate>().Include(m => m.Items).SingleOrDefaultAsync(m => m.Id == menuId, cancellationToken)
        ?? throw new NotFoundException("MENU", menuId);

    /// ux_menus_daily / ux_menus_weekly (05 §5.6) → 409 MenuAlreadyExists com o id do existente.
    public static async Task EnsureSlotFreeAsync(
        AppDbContext db, MenuType menuType, MenuKind kind, DateOnly? date, int? dayOfWeek, CancellationToken cancellationToken)
    {
        var existing = await db.Set<MenuAggregate>().AsNoTracking()
            .Where(m => m.MenuType == menuType && m.Kind == kind)
            .Where(m => kind == MenuKind.Daily ? m.Date == date : m.DayOfWeek == dayOfWeek)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is { } id)
        {
            throw new BusinessException(
                ErrorCodes.MenuAlreadyExists,
                extensions: new Dictionary<string, object?> { ["existingMenuId"] = id });
        }
    }

    public static async Task<IReadOnlyDictionary<Guid, MenuProduct>> ProductsAsync(
        ICatalogReader catalog, IReadOnlyList<MenuItemInput> items, CancellationToken cancellationToken)
    {
        var products = await catalog.GetProductsAsync(items.Select(i => i.ProductId).Distinct().ToList(), cancellationToken);
        return products.ToDictionary(p => p.Key, p => new MenuProduct(p.Value.Id, p.Value.Kind, p.Value.DefaultPrice, p.Value.IsActive));
    }

    /// 1 = segunda … 7 = domingo, como `day_of_week` (05 §5.6).
    public static int IsoDayOfWeek(DateOnly date) => date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    public static object AuditView(MenuAggregate m) => new
    {
        menuType = UpperSnakeEnumConverter<MenuType>.ToText(m.MenuType),
        kind = UpperSnakeEnumConverter<MenuKind>.ToText(m.Kind),
        m.Date,
        m.DayOfWeek,
        m.SourceMenuId,
        items = m.Items.Select(i => new { i.ProductId, i.IsAvailable, pfPrice = i.PfPrice?.ToString() }).ToList(),
    };
}

/// GET /menus/current: o DAILY da data do expediente aberto. Sem ele, 404 com as opções de reaproveitamento (RN-003.2/3.4).
internal sealed class GetCurrentMenuQueryHandler(AppDbContext db, IOpenBusinessDate openDay, MenuDtoBuilder dtos)
    : IQueryHandler<GetCurrentMenuQuery, MenuDto>
{
    public async Task<MenuDto> HandleAsync(GetCurrentMenuQuery query, CancellationToken cancellationToken)
    {
        var date = await openDay.GetAsync(cancellationToken) ?? throw new BusinessException(ErrorCodes.BusinessDayRequired);
        var menus = db.Set<MenuAggregate>().AsNoTracking().Where(m => m.MenuType == query.MenuType);

        var daily = await menus.Include(m => m.Items)
            .SingleOrDefaultAsync(m => m.Kind == MenuKind.Daily && m.Date == date, cancellationToken);
        if (daily is not null)
        {
            return await dtos.BuildAsync(daily, cancellationToken);
        }

        DateOnly yesterday = date.AddDays(-1), lastWeek = date.AddDays(-7);
        var dayOfWeek = MenuRules.IsoDayOfWeek(date);
        var sources = await menus
            .Where(m => (m.Kind == MenuKind.Daily && (m.Date == yesterday || m.Date == lastWeek))
                || (m.Kind == MenuKind.WeeklyTemplate && m.DayOfWeek == dayOfWeek))
            .Select(m => new { m.Id, m.Kind, m.Date })
            .ToListAsync(cancellationToken);

        var label = query.MenuType == MenuType.Marmita ? "marmitas" : "PF";
        throw new BusinessException(
            ErrorCodes.MenuNotFound,
            $"Ainda não há cardápio de {label} para hoje.",
            new Dictionary<string, object?>
            {
                ["menuType"] = UpperSnakeEnumConverter<MenuType>.ToText(query.MenuType),
                ["businessDate"] = date,
                ["sources"] = new
                {
                    yesterdayMenuId = sources.FirstOrDefault(s => s.Kind == MenuKind.Daily && s.Date == yesterday)?.Id,
                    lastWeekSameDayMenuId = sources.FirstOrDefault(s => s.Kind == MenuKind.Daily && s.Date == lastWeek)?.Id,
                    weeklyTemplateId = sources.FirstOrDefault(s => s.Kind == MenuKind.WeeklyTemplate)?.Id,
                },
            });
    }
}

/// ADR-0038 §3–4: clona o modelo do dia da semana como DAILY quando a data ainda não tem cardápio.
/// Auditado com origem SYSTEM e `createdBy` nulo. Produto desativado não entra (RN-002.6). Só com o módulo `DAILY_MENU`
/// (ADR-0054 item 18): numa lanchonete, abrir o expediente não cria cardápio do dia.
internal sealed class MenuMaterializer(
    AppDbContext db,
    IIdGenerator ids,
    ICatalogReader catalog,
    ITenantModules modules,
    IAuditWriter audit,
    TimeProvider time) : IMenuMaterializer
{
    public async Task<IReadOnlyList<MaterializedMenuDto>> MaterializeForAsync(DateOnly businessDate, CancellationToken cancellationToken)
    {
        if (!await modules.HasAsync(TenantModule.DailyMenu, cancellationToken))
        {
            return [];
        }

        var dayOfWeek = MenuRules.IsoDayOfWeek(businessDate);
        var existingDaily = await db.Set<MenuAggregate>().AsNoTracking()
            .Where(m => m.Kind == MenuKind.Daily && m.Date == businessDate)
            .Select(m => m.MenuType)
            .ToListAsync(cancellationToken);

        var templates = await db.Set<MenuAggregate>().Include(m => m.Items)
            .Where(m => m.Kind == MenuKind.WeeklyTemplate && m.DayOfWeek == dayOfWeek && !existingDaily.Contains(m.MenuType))
            .OrderBy(m => m.MenuType)
            .ToListAsync(cancellationToken);
        if (templates.Count == 0)
        {
            return [];
        }

        var products = await catalog.GetProductsAsync(templates.SelectMany(t => t.Items).Select(i => i.ProductId).Distinct().ToList(), cancellationToken);
        var now = time.GetUtcNow();
        var result = new List<MaterializedMenuDto>();

        foreach (var template in templates)
        {
            var daily = template.CloneAs(
                ids.New(), MenuKind.Daily, businessDate, dayOfWeek: null, createdBy: null, ids.New, now,
                keep: item => products.TryGetValue(item.ProductId, out var p) && p.IsActive);
            db.Add(daily);
            audit.Add("MenuMaterialized", daily.SyncEntityType, daily.Id, after: MenuRules.AuditView(daily), origin: AuditOrigins.System);
            result.Add(new MaterializedMenuDto(daily.Id, daily.MenuType, template.Id));
        }

        return result;
    }
}
