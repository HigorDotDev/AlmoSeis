using Deliverei.SharedKernel.Domain;

namespace Deliverei.Modules.Catalog.Contracts;

// Banco de itens prontos (ADR-0064 itens 1 a 11; 06 §6.5 "Itens prontos").

/// Para onde a cópia vai: o cardápio fixo da lanchonete ou os produtos do restaurante.
public enum StarterTarget
{
    FixedMenu,
    Products,
}

public enum StarterKind
{
    Category,
    Addon,
    Beverage,
    MainDish,
    SideDish,
}

/// `NONE`: o item não tem preço. `OPTIONAL`: pode ficar sem. `REQUIRED`: sem preço não entra (ADR-0064 item 5).
public enum StarterPriceRule
{
    None,
    Optional,
    Required,
}

/// `ITEM`: um preço por item. `SECTION`: o mesmo preço para todos os itens da seção (o tamanho da bebida).
public enum StarterPriceScope
{
    Item,
    Section,
}

public sealed record StarterItemsDto(IReadOnlyList<StarterSectionDto> Sections);

/// `currentPrice`: o tamanho da bebida já existe no cardápio fixo com este preço, que vale para os sabores novos.
public sealed record StarterSectionDto(
    string Code,
    StarterTarget Target,
    StarterKind Kind,
    string Title,
    StarterPriceRule PriceRule,
    StarterPriceScope PriceScope,
    Money? CurrentPrice,
    IReadOnlyList<StarterItemDto> Items);

/// `isSuggested`: combina com os rótulos do estabelecimento. `isAdded`: já existe um item ativo com este nome.
public sealed record StarterItemDto(string Code, string Name, string? ImageUrl, bool IsSuggested, bool IsAdded);

public sealed record GetStarterItemsQuery;

public sealed record StarterItemInput(string Code, Money? Price);

/// `sellBeveragesOnSite`: liga o "vende no site", pelo preço de balcão, nos tamanhos de bebida criados no cardápio fixo.
public sealed record ImportStarterItemsCommand(IReadOnlyList<StarterItemInput> Items, bool SellBeveragesOnSite = false);

/// `unlinkedAddonGroups`: grupos que ficaram sem categoria e por isso ainda não aparecem em prato nenhum.
public sealed record StarterImportDto(int Created, int Skipped, IReadOnlyList<string> UnlinkedAddonGroups);
