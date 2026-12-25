using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;

namespace Deliverei.Modules.Ordering.Application;

/// Preço do carrinho da página contra o cardápio público do dia (o mesmo que a página mostrou). Linha com tamanho, prato,
/// acompanhamento, adicional ou bebida fora do cardápio, indisponível ou escondido → indisponível (ADR-0044 item 21).
internal static class WebOrderCart
{
    public static CartQuoteDto Price(IReadOnlyList<PublicOrderItemInput> items, PublicMenuDto menu, Money deliveryFee)
    {
        var sizes = menu.MarmitaSizes.ToDictionary(s => s.Id);
        var mains = menu.MainDishes.ToDictionary(d => d.ProductId);
        var sides = menu.SideDishes.ToDictionary(d => d.ProductId);
        var addons = menu.Addons.ToDictionary(p => p.ProductId);
        var beverages = menu.Beverages.ToDictionary(p => p.ProductId);

        var lines = new List<CartLineDto>();
        var unavailable = new List<Guid>();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var ok = true;
            string? name = null;
            var unit = Money.Zero;
            var addonsPerUnit = Money.Zero;

            if (item.ItemKind == OrderItemKind.Marmita)
            {
                if (item.MarmitaSizeId is { } sizeId && sizes.TryGetValue(sizeId, out var size))
                {
                    (name, unit) = ($"Marmita {size.Name}", size.Price);
                }
                else
                {
                    ok = false;
                }

                foreach (var id in item.MainDishProductIds ?? [])
                {
                    ok &= Dish(mains, id, unavailable);
                }

                foreach (var id in item.SideDishProductIds ?? [])
                {
                    ok &= Dish(sides, id, unavailable);
                }

                foreach (var addon in item.Addons ?? [])
                {
                    if (addons.TryGetValue(addon.ProductId, out var product) && product.IsAvailable)
                    {
                        addonsPerUnit += product.Price * addon.Quantity;
                    }
                    else
                    {
                        ok = false;
                        unavailable.Add(addon.ProductId);
                    }
                }
            }
            else if (item.ProductId is { } productId && beverages.TryGetValue(productId, out var beverage) && beverage.IsAvailable)
            {
                (name, unit) = (beverage.Name, beverage.Price);
            }
            else
            {
                ok = false;
                if (item.ProductId is { } missing)
                {
                    unavailable.Add(missing);
                }
            }

            lines.Add(ok
                ? new CartLineDto(index, name, true, unit, (unit + addonsPerUnit) * item.Quantity)
                : new CartLineDto(index, name, false, null, null));
        }

        var itemsTotal = Money.Sum(lines.Where(l => l.Available).Select(l => l.LineTotal!.Value));
        return new CartQuoteDto(lines, unavailable.Distinct().ToList(), itemsTotal, deliveryFee, itemsTotal + deliveryFee);
    }

    /// Carrinho `A_LA_CARTE` da lanchonete (EP-003 fatia 5) contra o cardápio fixo, com o mesmo resolvedor do pedido
    /// (`FixedMenuItems`) em modo página: só o que vende no site, pelo preço de site. Linha com algo pausado, inativo, de
    /// outro estabelecimento ou que não vende no site → `available: false`; os ids dela que não estão à venda vão em
    /// `unavailableProductIds`. Escolha incoerente com o cardápio (sabor faltando, tamanho de um prato sem tamanho,
    /// componente repetido) é erro de formato: `422` no campo, como no app.
    public static CartQuoteDto PriceFixedMenu(IReadOnlyList<OrderItemInput> items, FixedMenuSnapshot menu, DateOnly businessDate, Money deliveryFee)
    {
        var resolver = new FixedMenuItems(menu, new ItemResolution(businessDate, PriceList.Site, OrderType.ALaCarte), siteOnly: true);
        var lines = new List<CartLineDto>();
        var unavailable = new List<Guid>();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            try
            {
                var resolved = resolver.ResolveLine(item, index);
                lines.Add(new CartLineDto(index, OrderItem.DisplayNameOf(resolved.Name, resolved.Fixed?.SizeName, resolved.Fixed?.FlavorName), true,
                    resolved.UnitPrice, FixedMenuItems.LineTotal(resolved)));
            }
            catch (BusinessException ex) when (ex.ErrorCode == ErrorCodes.ProductUnavailable)
            {
                lines.Add(new CartLineDto(index, FixedName(item, menu), false, null, null));
                unavailable.AddRange(UnavailableIds(item, menu));
            }
        }

        var itemsTotal = Money.Sum(lines.Where(l => l.Available).Select(l => l.LineTotal!.Value));
        return new CartQuoteDto(lines, unavailable.Distinct().ToList(), itemsTotal, deliveryFee, itemsTotal + deliveryFee);
    }

    /// Nome da linha indisponível, quando o item ainda existe no cardápio.
    private static string? FixedName(OrderItemInput item, FixedMenuSnapshot menu) => item.ItemKind switch
    {
        OrderItemKind.FixedDish when item.DishId is { } id && menu.Dishes.TryGetValue(id, out var dish) =>
            item.DishSizeId is { } sizeId && dish.Sizes.TryGetValue(sizeId, out var size) ? $"{dish.Name} {size.Name}" : dish.Name,
        OrderItemKind.FixedBeverage when item.BeverageSizeId is { } id && menu.BeverageSizes.TryGetValue(id, out var size) => $"{size.TypeName} {size.Name}",
        OrderItemKind.Combo when item.ComboId is { } id && menu.Combos.TryGetValue(id, out var combo) => combo.Name,
        _ => null,
    };

    /// Os ids da linha que não estão à venda na página agora: prato, tamanho, tamanho de bebida e combo que não vendem no
    /// site ou não estão vendáveis; sabores e opções pausados ou inexistentes; o componente pausado do combo.
    private static List<Guid> UnavailableIds(OrderItemInput item, FixedMenuSnapshot menu)
    {
        IEnumerable<Guid> Options(IReadOnlyList<GroupAddonInput>? addons, FixedMenuDish? dish) =>
            (addons ?? []).Where(a => !menu.AddonOptions.TryGetValue(a.AddonOptionId, out var option) || !option.IsSellable
                    || dish is null || !dish.AddonOptionIds.Contains(a.AddonOptionId))
                .Select(a => a.AddonOptionId);

        static IEnumerable<Guid> Flavor(FixedMenuBeverageSize? size, Guid? flavorId) =>
            flavorId is { } id && (size is null || !size.Flavors.TryGetValue(id, out var flavor) || !flavor.IsSellable) ? [id] : [];

        var ids = new List<Guid>();
        switch (item.ItemKind)
        {
            case OrderItemKind.FixedDish:
            {
                var dish = item.DishId is { } dishId && menu.Dishes.TryGetValue(dishId, out var d) ? d : null;
                var size = dish is not null && item.DishSizeId is { } sizeId && dish.Sizes.TryGetValue(sizeId, out var z) ? z : null;
                if (item.DishId is { } chosenDish && (dish is null || !dish.IsSellable || (!dish.HasSizes && !dish.Price!.IsOnSite)))
                {
                    ids.Add(chosenDish);
                }

                if (item.DishSizeId is { } chosenSize && (size is null || !size.IsSellable || !size.Price.IsOnSite))
                {
                    ids.Add(chosenSize);
                }

                ids.AddRange(Options(item.GroupAddons, dish));
                break;
            }

            case OrderItemKind.FixedBeverage:
            {
                var size = item.BeverageSizeId is { } sizeId && menu.BeverageSizes.TryGetValue(sizeId, out var z) ? z : null;
                if (item.BeverageSizeId is { } id && (size is null || !size.IsSellable || !size.Price.IsOnSite))
                {
                    ids.Add(id);
                }

                ids.AddRange(Flavor(size, item.BeverageFlavorId));
                break;
            }

            case OrderItemKind.Combo:
            {
                var combo = item.ComboId is { } comboId && menu.Combos.TryGetValue(comboId, out var c) ? c : null;
                if (item.ComboId is { } id && (combo is null || !combo.IsSellable || !combo.Price.IsOnSite))
                {
                    ids.Add(id);
                }

                foreach (var component in combo?.Components.Where(x => !x.IsSellable) ?? [])
                {
                    ids.Add(component.DishSizeId ?? component.DishId ?? component.BeverageSizeId ?? component.Id);
                }

                foreach (var part in item.Parts ?? [])
                {
                    var component = combo?.Components.FirstOrDefault(x => x.Id == part.ComboComponentId);
                    var size = component?.BeverageSizeId is { } sizeId && menu.BeverageSizes.TryGetValue(sizeId, out var z) ? z : null;
                    ids.AddRange(Flavor(size, part.BeverageFlavorId));
                    var dish = component?.DishId is { } dishId && menu.Dishes.TryGetValue(dishId, out var d) ? d : null;
                    ids.AddRange(Options(part.GroupAddons, dish));
                }

                break;
            }
        }

        return ids;
    }

    private static bool Dish(Dictionary<Guid, PublicDishDto> section, Guid id, List<Guid> unavailable)
    {
        if (section.TryGetValue(id, out var dish) && dish.IsAvailable)
        {
            return true;
        }

        unavailable.Add(id);
        return false;
    }
}
