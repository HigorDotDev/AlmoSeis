using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Storage;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Catalog.Domain;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Catalog.Application;

// Banco de itens prontos (ADR-0064; 06 §6.5 "Itens prontos"): ver as sugestões e copiar as escolhidas para o cadastro.

internal sealed class ImportStarterItemsCommandValidator : AbstractValidator<ImportStarterItemsCommand>
{
    public const int MaxItems = 200;

    public ImportStarterItemsCommandValidator()
    {
        RuleFor(x => x.Items).NotEmpty().WithMessage("Escolha pelo menos um item.")
            .Must(i => i is null || i.Count <= MaxItems).WithMessage($"No máximo {MaxItems} itens por vez.");
        RuleForEach(x => x.Items).ChildRules(i => i.RuleFor(x => x.Code).NotEmpty().MaximumLength(80));
    }
}

/// O cadastro ativo do tenant, para saber o que do banco já existe. O nome compara sem diferenciar maiúsculas, como os
/// índices `ux_*_active_name`. Rastreado: a importação acrescenta nas mesmas raízes.
internal sealed class StarterExisting
{
    private StarterExisting()
    {
    }

    public List<DishCategory> Categories { get; private init; } = [];
    public List<BeverageType> BeverageTypes { get; private init; } = [];
    public List<AddonGroup> AddonGroups { get; private init; } = [];
    public HashSet<(ProductKind Kind, string Name)> Products { get; private init; } = [];

    public static async Task<StarterExisting> LoadAsync(AppDbContext db, IReadOnlyCollection<StarterTarget> targets, CancellationToken ct)
    {
        var fixedMenu = targets.Contains(StarterTarget.FixedMenu);
        return new StarterExisting
        {
            Categories = fixedMenu ? await db.Set<DishCategory>().Where(c => c.IsActive).ToListAsync(ct) : [],
            BeverageTypes = fixedMenu
                ? await db.Set<BeverageType>().Include(t => t.Sizes).ThenInclude(s => s.Flavors).AsSplitQuery().Where(t => t.IsActive).ToListAsync(ct)
                : [],
            AddonGroups = fixedMenu
                ? await db.Set<AddonGroup>().Include(g => g.Options).Include(g => g.Links).AsSplitQuery().Where(g => g.IsActive).ToListAsync(ct)
                : [],
            Products = targets.Contains(StarterTarget.Products)
                ? (await db.Set<Product>().Where(p => p.IsActive).Select(p => new { p.Kind, p.Name }).ToListAsync(ct))
                    .Select(p => (p.Kind, Key(p.Name))).ToHashSet()
                : [],
        };
    }

    public DishCategory? Category(string name) => Categories.FirstOrDefault(c => Same(c.Name, name));

    public BeverageType? BeverageType(StarterSection section) => BeverageTypes.FirstOrDefault(t => Same(t.Name, section.Parent!));

    public BeverageSize? BeverageSize(StarterSection section) =>
        BeverageType(section)?.Sizes.FirstOrDefault(s => s.IsActive && Same(s.Name, section.SizeName!));

    public AddonGroup? AddonGroup(StarterSection section) => AddonGroups.FirstOrDefault(g => Same(g.Name, section.Parent!));

    public bool Has(StarterSection section, StarterItem item) => (section.Target, section.Kind) switch
    {
        (StarterTarget.FixedMenu, StarterKind.Category) => Category(item.Name) is not null,
        (StarterTarget.FixedMenu, StarterKind.Beverage) => BeverageSize(section)?.Flavors.Any(f => f.IsActive && Same(f.Name, item.Name)) == true,
        (StarterTarget.FixedMenu, _) => AddonGroup(section)?.Options.Any(o => o.IsActive && Same(o.Name, item.Name)) == true,
        _ => Products.Contains((ProductKindOf(section.Kind), Key(item.Name))),
    };

    public static ProductKind ProductKindOf(StarterKind kind) => kind switch
    {
        StarterKind.MainDish => ProductKind.MainDish,
        StarterKind.SideDish => ProductKind.SideDish,
        StarterKind.Beverage => ProductKind.Beverage,
        _ => ProductKind.Addon,
    };

    private static string Key(string name) => name.Trim().ToLowerInvariant();

    private static bool Same(string a, string b) => Key(a) == Key(b);
}

/// As partes do banco que o estabelecimento pode usar, pelos **módulos** (ADR-0054 item 13); o rótulo só marca a sugestão.
internal static class StarterScope
{
    private static readonly TenantModule[] ProductModules = [TenantModule.Marmita, TenantModule.Pf, TenantModule.Kilo, TenantModule.DailyMenu];

    public static async Task<IReadOnlyList<StarterTarget>> TargetsAsync(ITenantModules modules, CancellationToken ct)
    {
        var enabled = await modules.GetAsync(ct);
        var targets = new List<StarterTarget>();
        if (enabled.Contains(TenantModule.FixedMenu))
        {
            targets.Add(StarterTarget.FixedMenu);
        }

        if (ProductModules.Any(enabled.Contains))
        {
            targets.Add(StarterTarget.Products);
        }

        return targets;
    }
}

internal sealed class GetStarterItemsQueryHandler(AppDbContext db, ITenantModules modules, ITenantLabelsReader labels, IObjectStorage storage)
    : IQueryHandler<GetStarterItemsQuery, StarterItemsDto>
{
    public async Task<StarterItemsDto> HandleAsync(GetStarterItemsQuery query, CancellationToken cancellationToken)
    {
        var targets = await StarterScope.TargetsAsync(modules, cancellationToken);
        var existing = await StarterExisting.LoadAsync(db, targets, cancellationToken);
        var own = await labels.GetAsync(cancellationToken);
        return new StarterItemsDto(StarterCatalog.Sections.Where(s => targets.Contains(s.Target)).Select(s => new StarterSectionDto(
            s.Code, s.Target, s.Kind, s.Title, s.PriceRule, s.PriceScope,
            s is { Target: StarterTarget.FixedMenu, Kind: StarterKind.Beverage } ? existing.BeverageSize(s)?.Price : null,
            s.Items.Select(i => new StarterItemDto(
                i.Code, i.Name, storage.PublicUrl(StarterCatalog.PhotoKey(i)), i.Labels is null || i.Labels.Any(own.Contains), existing.Has(s, i))).ToList()))
            .ToList());
    }
}

/// Copia os itens escolhidos, tudo ou nada (a transação é a da idempotência). O que já existe é pulado, sem erro. Só
/// acrescenta: nunca muda preço, nome ou foto do que o estabelecimento já tem, por isso não pede `If-Match`.
internal sealed class ImportStarterItemsHandler(
    AppDbContext db, ITenantContext tenant, ITenantModules modules, IIdGenerator ids, IAuditWriter audit, TimeProvider time)
    : ICommandHandler<ImportStarterItemsCommand, StarterImportDto>
{
    private sealed record Pick(StarterSection Section, StarterItem Item, Money? Price, int Index);

    public async Task<StarterImportDto> HandleAsync(ImportStarterItemsCommand command, CancellationToken cancellationToken)
    {
        var targets = await StarterScope.TargetsAsync(modules, cancellationToken);
        var existing = await StarterExisting.LoadAsync(db, targets, cancellationToken);
        var picks = Resolve(command.Items, targets);
        var added = picks.Where(p => !existing.Has(p.Section, p.Item)).ToList();
        foreach (var pick in added)
        {
            EnsurePrice(pick, existing);
        }

        // Categorias primeiro: o grupo de adicionais se liga também às que entram agora.
        AddCategories(added.Where(p => p.Section.Kind == StarterKind.Category).ToList(), existing);
        var unlinked = new List<string>();
        foreach (var section in added.Where(p => p.Section.Target == StarterTarget.FixedMenu && p.Section.Kind == StarterKind.Addon).GroupBy(p => p.Section))
        {
            if (!AddOptions(section.Key, section.ToList(), existing))
            {
                unlinked.Add(section.Key.Parent!);
            }
        }

        foreach (var type in added.Where(p => p.Section.Target == StarterTarget.FixedMenu && p.Section.Kind == StarterKind.Beverage).GroupBy(p => p.Section.Parent!))
        {
            AddBeverages(type.Key, type.GroupBy(p => p.Section).ToList(), existing, command.SellBeveragesOnSite);
        }

        AddProducts(added.Where(p => p.Section.Target == StarterTarget.Products));
        return new StarterImportDto(added.Count, picks.Count - added.Count, unlinked);
    }

    private static List<Pick> Resolve(IReadOnlyList<StarterItemInput> inputs, IReadOnlyList<StarterTarget> targets)
    {
        var byCode = StarterCatalog.Sections.Where(s => targets.Contains(s.Target))
            .SelectMany(s => s.Items.Select(i => (Section: s, Item: i))).ToDictionary(x => x.Item.Code, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var picks = new List<Pick>();
        for (var i = 0; i < inputs.Count; i++)
        {
            if (!byCode.TryGetValue(inputs[i].Code, out var found))
            {
                throw BusinessException.Validation($"items[{i}].code", "Este item não está disponível. Atualize a lista.");
            }

            if (!seen.Add(inputs[i].Code))
            {
                throw BusinessException.Validation($"items[{i}].code", "Item repetido.");
            }

            picks.Add(new Pick(found.Section, found.Item, inputs[i].Price, i));
        }

        // Bebida: um preço por tamanho.
        foreach (var section in picks.Where(p => p.Section.PriceScope == StarterPriceScope.Section).GroupBy(p => p.Section))
        {
            var first = section.First();
            if (section.FirstOrDefault(p => p.Price != first.Price) is { } other)
            {
                throw BusinessException.Validation($"items[{other.Index}].price", "O preço é o mesmo para todos os sabores do tamanho.");
            }
        }

        return picks;
    }

    private static void EnsurePrice(Pick pick, StarterExisting existing)
    {
        var (section, _, price, index) = pick;
        var field = $"items[{index}].price";
        switch (section.PriceRule)
        {
            case StarterPriceRule.None when price is not null:
                throw BusinessException.Validation(field, "Este item não tem preço.");
            case StarterPriceRule.Required when price is null:
                if (section is { Target: StarterTarget.FixedMenu, Kind: StarterKind.Beverage } && existing.BeverageSize(section) is not null)
                {
                    return; // o tamanho já tem o preço dele
                }

                throw BusinessException.Validation(field, "Informe o preço.");
            default:
                if (price is { } value && (value.IsNegative || (section.Kind == StarterKind.Beverage && value == Money.Zero)))
                {
                    throw BusinessException.Validation(field, value.IsNegative ? FixedMenuLimits.NonNegativePrice : FixedMenuLimits.PositivePrice);
                }

                return;
        }
    }

    private void AddCategories(IReadOnlyList<Pick> picks, StarterExisting existing)
    {
        var order = NextOrder(existing.Categories.Select(c => c.SortOrder));
        foreach (var pick in picks)
        {
            var category = DishCategory.Create(ids.New(), tenant.TenantId!.Value, pick.Item.Name, order++, time.GetUtcNow());
            db.Add(category);
            existing.Categories.Add(category);
            audit.Add(FixedMenuRules.Created, category.SyncEntityType, category.Id, after: FixedMenuRules.AuditView(category));
        }
    }

    /// Acrescenta as opções ao grupo do banco (criado se preciso). Devolve se o grupo está ligado a algo. O vínculo só é
    /// posto em grupo sem nenhum: se o estabelecimento escolheu onde ele vale, a importação respeita.
    private bool AddOptions(StarterSection section, IReadOnlyList<Pick> picks, StarterExisting existing)
    {
        var categories = section.LinkTo!.Select(existing.Category).OfType<DishCategory>().Select(c => c.Id).ToList();
        var group = existing.AddonGroup(section);
        var current = group?.Options.Where(o => o.IsActive).ToList() ?? [];
        var order = NextOrder(current.Select(o => o.SortOrder));
        var options = current.Select(o => new AddonOptionSpec(o.Id, o.Name, o.Price, o.SortOrder))
            .Concat(picks.Select(p => new AddonOptionSpec(null, p.Item.Name, p.Price!.Value, order++, StarterCatalog.PhotoKey(p.Item))))
            .ToList();
        EnsureLimit(options.Count, FixedMenuLimits.MaxOptions, picks[0], $"O grupo “{section.Parent}” passaria de {FixedMenuLimits.MaxOptions} opções.");

        if (group is null)
        {
            group = AddonGroup.Create(
                ids.New(), tenant.TenantId!.Value, section.Parent!, NextOrder(existing.AddonGroups.Select(g => g.SortOrder)), options, categories, [],
                ids.New, time.GetUtcNow());
            db.Add(group);
            existing.AddonGroups.Add(group);
            audit.Add(FixedMenuRules.Created, group.SyncEntityType, group.Id, after: FixedMenuRules.AuditView(group));
            return group.Links.Count > 0;
        }

        var before = FixedMenuRules.AuditView(group);
        group.Apply(
            default, default, default, new Optional<IReadOnlyList<AddonOptionSpec>>(options),
            group.Links.Count == 0 ? new Optional<IReadOnlyList<Guid>>(categories) : default, default, ids.New, time.GetUtcNow());
        audit.Add(FixedMenuRules.Updated, group.SyncEntityType, group.Id, before: before, after: FixedMenuRules.AuditView(group));
        return group.Links.Count > 0;
    }

    private void AddBeverages(string typeName, IReadOnlyList<IGrouping<StarterSection, Pick>> sections, StarterExisting existing, bool sellOnSite)
    {
        var type = existing.BeverageType(sections[0].Key);
        var current = type?.Sizes.Where(s => s.IsActive).ToList() ?? [];
        var sizeOrder = NextOrder(current.Select(s => s.SortOrder));
        var bySize = sections.ToDictionary(s => existing.BeverageSize(s.Key)?.Id ?? Guid.NewGuid());
        var sizes = current.Select(s => new BeverageSizeSpec(
                s.Id, s.Name, s.Price, s.SellsOnSite, s.SitePrice, s.SortOrder,
                Flavors(s.Flavors.Where(f => f.IsActive).ToList(), bySize.GetValueOrDefault(s.Id))))
            .Concat(sections.Where(s => existing.BeverageSize(s.Key) is null).Select(s => new BeverageSizeSpec(
                null, s.Key.SizeName!, s.First().Price!.Value, sellOnSite, null, sizeOrder++, Flavors([], s))))
            .ToList();
        EnsureLimit(sizes.Count, FixedMenuLimits.MaxSizes, sections[0].First(), $"“{typeName}” passaria de {FixedMenuLimits.MaxSizes} tamanhos.");

        if (type is null)
        {
            type = BeverageType.Create(
                ids.New(), tenant.TenantId!.Value, typeName, NextOrder(existing.BeverageTypes.Select(t => t.SortOrder)), sizes, ids.New, time.GetUtcNow());
            db.Add(type);
            existing.BeverageTypes.Add(type);
            audit.Add(FixedMenuRules.Created, type.SyncEntityType, type.Id, after: FixedMenuRules.AuditView(type));
            return;
        }

        var before = FixedMenuRules.AuditView(type);
        type.Apply(default, default, default, new Optional<IReadOnlyList<BeverageSizeSpec>>(sizes), ids.New, time.GetUtcNow());
        audit.Add(FixedMenuRules.Updated, type.SyncEntityType, type.Id, before: before, after: FixedMenuRules.AuditView(type));
    }

    private static List<BeverageFlavorSpec> Flavors(IReadOnlyList<BeverageFlavor> current, IEnumerable<Pick>? picks)
    {
        var order = NextOrder(current.Select(f => f.SortOrder));
        var added = picks?.ToList() ?? [];
        var flavors = current.Select(f => new BeverageFlavorSpec(f.Id, f.Name, f.ExtraPrice, f.SortOrder))
            .Concat(added.Select(p => new BeverageFlavorSpec(null, p.Item.Name, Money.Zero, order++, StarterCatalog.PhotoKey(p.Item))))
            .ToList();
        if (added.Count > 0)
        {
            EnsureLimit(flavors.Count, FixedMenuLimits.MaxFlavors, added[0], $"O tamanho passaria de {FixedMenuLimits.MaxFlavors} sabores.");
        }

        return flavors;
    }

    /// Bebida nasce visível na página pelo preço de balcão, como no `POST /products`.
    private void AddProducts(IEnumerable<Pick> picks)
    {
        foreach (var (section, item, price, _) in picks)
        {
            var product = Product.Create(
                ids.New(), tenant.TenantId!.Value, StarterExisting.ProductKindOf(section.Kind), item.Name, null, item.ProductCategory, price, null,
                time.GetUtcNow(), imageStorageKey: StarterCatalog.PhotoKey(item));
            db.Add(product);
            audit.Add("ProductCreated", product.SyncEntityType, product.Id, after: ProductRules.AuditView(product));
        }
    }

    private static int NextOrder(IEnumerable<int> orders) => orders.DefaultIfEmpty(0).Max() + 1;

    private static void EnsureLimit(int count, int max, Pick pick, string message)
    {
        if (count > max)
        {
            throw BusinessException.Validation($"items[{pick.Index}].code", message);
        }
    }
}
