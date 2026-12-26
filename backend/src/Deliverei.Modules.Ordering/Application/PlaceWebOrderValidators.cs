using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Domain;
using FluentValidation;

namespace Deliverei.Modules.Ordering.Application;

/// Formato do envio (06 §6.19). Marmita: limites do ADR-0044 item 4 (decisão do usuário: 20 marmitas, sem pedido só de
/// bebidas). Lanchonete (EP-003 Q-318): pelo menos 1 prato ou combo, até 20 pratos e combos somados; as mesmas 30 linhas
/// e 1 a 20 por linha. Um tipo por pedido (Q-317): item de outra seção → `422` em `items[i].itemKind`.
internal sealed class PlaceWebOrderRequestValidator : AbstractValidator<PlaceWebOrderRequest>
{
    private static readonly PublicOrderItemValidator MarmitaItems = new(OrderType.Marmita);
    private static readonly PublicOrderItemValidator ALaCarteItems = new(OrderType.ALaCarte);

    public PlaceWebOrderRequestValidator()
    {
        RuleFor(x => x.CustomerName).Must(n => n is not null && n.Trim().Length is >= 2 and <= 80).WithMessage("Informe seu nome (2 a 80 caracteres).");
        RuleFor(x => x.CustomerPhone).Must(p => BrazilianPhone.Normalize(p) is not null).WithMessage(BrazilianPhone.Message);
        RuleFor(x => x.FulfillmentType).Must(f => f is FulfillmentType.Delivery or FulfillmentType.Pickup).WithMessage("Escolha entrega ou retirada.");
        RuleFor(x => x.DeliveryAddress).NotNull().WithMessage("Informe o endereço de entrega.").When(x => x.FulfillmentType == FulfillmentType.Delivery);
        RuleFor(x => x.DeliveryAddress).Null().WithMessage("Retirada não tem endereço de entrega.").When(x => x.FulfillmentType == FulfillmentType.Pickup);
        RuleFor(x => x.DeliveryQuoteId).NotNull().WithMessage("Calcule a taxa de entrega antes de enviar o pedido.").When(x => x.FulfillmentType == FulfillmentType.Delivery);
        RuleFor(x => x.DeliveryAddress!.Street).NotEmpty().MaximumLength(120).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.Number).MaximumLength(10).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.Complement).MaximumLength(60).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.Neighborhood).MaximumLength(60).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.City).MaximumLength(80).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.ZipCode).Must(ZipCode.IsValid).WithMessage(ZipCode.RequiredMessage).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.State).Matches("^[A-Za-z]{2}$").When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.DeliveryAddress!.Reference).MaximumLength(120).When(x => x.DeliveryAddress is not null);
        RuleFor(x => x.Notes).MaximumLength(PublicOrderLimits.NotesMaxLength);
        RuleFor(x => x.ChangeFor).Must(c => c is null || c.Value > Money.Zero).WithMessage("Informe um valor maior que zero.");
        RuleFor(x => x.ChangeFor).Null().WithMessage("Troco só para pagamento em dinheiro.").When(x => x.ExpectedPaymentMethod != ExpectedPaymentMethod.Cash);
        RuleFor(x => x.ExpectedTotal).Must(t => !t.IsNegative).WithMessage("Total inválido.");

        RuleFor(x => x.OrderType).Must(t => t is null or OrderType.Marmita or OrderType.ALaCarte)
            .WithMessage("A página vende marmitas ou o cardápio da lanchonete.");

        // Marmita (ADR-0044 itens 3 e 4).
        RuleFor(x => x.Items).NotEmpty().WithMessage("O pedido precisa de pelo menos 1 marmita.")
            .Must(items => items is null || items.Count <= PublicOrderLimits.MaxLines)
            .WithMessage($"Até {PublicOrderLimits.MaxLines} itens por pedido. Para mais, fale com o restaurante.")
            .Must(items => items is null || items.Count == 0 || items.Any(i => i.ItemKind == OrderItemKind.Marmita))
            .WithMessage("O pedido precisa de pelo menos 1 marmita.")
            .Must(items => items is null || items.Where(i => i.ItemKind == OrderItemKind.Marmita).Sum(i => (long)i.Quantity) <= PublicOrderLimits.MaxMarmitas)
            .WithMessage($"Até {PublicOrderLimits.MaxMarmitas} marmitas por pedido. Para mais, fale com o restaurante.")
            .When(x => x.EffectiveOrderType != OrderType.ALaCarte);

        // Lanchonete (EP-003 Q-318): bebida sozinha não é pedido.
        RuleFor(x => x.Items).NotEmpty().WithMessage("O pedido precisa de pelo menos 1 prato ou combo.")
            .Must(items => items is null || items.Count <= PublicOrderLimits.MaxLines)
            .WithMessage($"Até {PublicOrderLimits.MaxLines} itens por pedido. Para mais, fale com o restaurante.")
            .Must(items => items is null || items.Count == 0 || items.Any(IsDishOrCombo))
            .WithMessage("O pedido precisa de pelo menos 1 prato ou combo.")
            .Must(items => items is null || items.Where(IsDishOrCombo).Sum(i => (long)i.Quantity) <= PublicOrderLimits.MaxDishesAndCombos)
            .WithMessage($"Até {PublicOrderLimits.MaxDishesAndCombos} pratos e combos por pedido. Para mais, fale com o restaurante.")
            .When(x => x.EffectiveOrderType == OrderType.ALaCarte);

        RuleForEach(x => x.Items).SetValidator(x => x.EffectiveOrderType == OrderType.ALaCarte ? ALaCarteItems : MarmitaItems);
    }

    private static bool IsDishOrCombo(PublicOrderItemInput item) => item.ItemKind is OrderItemKind.FixedDish or OrderItemKind.Combo;
}

/// Linha do envio. Os campos de outro tipo de item vêm nulos (`productId` num `FIXED_DISH`, `dishId` numa marmita), como
/// no app (06 §6.9).
internal sealed class PublicOrderItemValidator : AbstractValidator<PublicOrderItemInput>
{
    public const string OneTypeMessage = "O carrinho aceita um tipo de pedido por vez: envie as marmitas e os lanches em pedidos separados.";

    public PublicOrderItemValidator(OrderType orderType)
    {
        RuleFor(x => x.Quantity).InclusiveBetween(1, PublicOrderLimits.MaxQuantityPerLine).WithMessage($"Deve ser entre 1 e {PublicOrderLimits.MaxQuantityPerLine}.");
        RuleFor(x => x.Notes).MaximumLength(PublicOrderLimits.NotesMaxLength);
        if (orderType == OrderType.ALaCarte)
        {
            FixedMenuRules();
            return;
        }

        RuleFor(x => x.ItemKind).Must(k => k is OrderItemKind.Marmita or OrderItemKind.Beverage)
            .WithMessage(x => x.ItemKind is OrderItemKind.FixedDish or OrderItemKind.FixedBeverage or OrderItemKind.Combo
                ? OneTypeMessage
                : "A página vende só marmitas e bebidas.");
        RuleFor(x => x.MarmitaSizeId).NotNull().WithMessage("Escolha o tamanho da marmita.").When(x => x.ItemKind == OrderItemKind.Marmita);
        RuleFor(x => x.MainDishProductIds).Must(m => m is { Count: >= 1 and <= 10 }).WithMessage("Escolha pelo menos um prato.").When(x => x.ItemKind == OrderItemKind.Marmita);
        RuleFor(x => x.SideDishProductIds).Must(s => s is null || s.Count <= 20).When(x => x.ItemKind == OrderItemKind.Marmita);
        RuleFor(x => x.Addons).Must(a => a is null || a.Count <= 10).When(x => x.ItemKind == OrderItemKind.Marmita);
        RuleForEach(x => x.Addons).ChildRules(a => a.RuleFor(y => y.Quantity).InclusiveBetween(1, PublicOrderLimits.MaxQuantityPerLine))
            .When(x => x.ItemKind == OrderItemKind.Marmita);
        RuleFor(x => x.ProductId).NotNull().WithMessage("Escolha a bebida.").When(x => x.ItemKind == OrderItemKind.Beverage);
        RuleFor(x => x.Addons).Must(a => a is null || a.Count == 0).WithMessage("Bebida não tem adicionais.").When(x => x.ItemKind == OrderItemKind.Beverage);
        RuleFor(x => x.MarmitaSizeId).Null().When(x => x.ItemKind == OrderItemKind.Beverage);
        RuleFor(x => x).Must(x => x.DishId is null && x.DishSizeId is null && x.BeverageSizeId is null && x.BeverageFlavorId is null
                && x.ComboId is null && x.GroupAddons is not { Count: > 0 } && x.Parts is not { Count: > 0 })
            .OverridePropertyName("itemKind").WithMessage(OneTypeMessage)
            .When(x => x.ItemKind is OrderItemKind.Marmita or OrderItemKind.Beverage);
    }

    /// `FIXED_DISH`, `FIXED_BEVERAGE` e `COMBO` no formato do `POST /orders` à la carte (06 §6.9, fatia 3).
    private void FixedMenuRules()
    {
        RuleFor(x => x.ItemKind).Must(k => k is OrderItemKind.FixedDish or OrderItemKind.FixedBeverage or OrderItemKind.Combo)
            .WithMessage(x => x.ItemKind is OrderItemKind.Marmita or OrderItemKind.Beverage
                ? OneTypeMessage
                : "A página da lanchonete vende pratos, bebidas e combos.");
        RuleFor(x => x).Must(x => x.MarmitaSizeId is null && x.ProductId is null && x.MainDishProductIds is not { Count: > 0 }
                && x.SideDishProductIds is not { Count: > 0 } && x.Addons is not { Count: > 0 })
            .OverridePropertyName("itemKind").WithMessage(OneTypeMessage)
            .When(x => x.ItemKind is OrderItemKind.FixedDish or OrderItemKind.FixedBeverage or OrderItemKind.Combo);

        // Prato avulso: o prato, o tamanho (conferido contra o cardápio) e os adicionais de grupo.
        RuleFor(x => x.DishId).NotNull().WithMessage("Escolha o prato.").When(x => x.ItemKind == OrderItemKind.FixedDish);
        RuleFor(x => x.GroupAddons).Must(a => a is null || a.Count <= 10).WithMessage("Até 10 adicionais por prato.")
            .When(x => x.ItemKind == OrderItemKind.FixedDish);
        RuleForEach(x => x.GroupAddons).ChildRules(a => a.RuleFor(y => y.Quantity).InclusiveBetween(1, PublicOrderLimits.MaxAddonQuantity)
                .WithMessage($"Deve ser entre 1 e {PublicOrderLimits.MaxAddonQuantity}."))
            .When(x => x.ItemKind == OrderItemKind.FixedDish);
        RuleFor(x => x).Must(x => x.BeverageSizeId is null && x.BeverageFlavorId is null && x.ComboId is null && x.Parts is not { Count: > 0 })
            .OverridePropertyName("itemKind").WithMessage("Prato não tem bebida nem partes de combo.")
            .When(x => x.ItemKind == OrderItemKind.FixedDish);

        // Bebida avulsa: tamanho e sabor (conferido contra o cardápio).
        RuleFor(x => x.BeverageSizeId).NotNull().WithMessage("Escolha a bebida.").When(x => x.ItemKind == OrderItemKind.FixedBeverage);
        RuleFor(x => x).Must(x => x.DishId is null && x.DishSizeId is null && x.ComboId is null && x.GroupAddons is not { Count: > 0 } && x.Parts is not { Count: > 0 })
            .OverridePropertyName("itemKind").WithMessage("Bebida não tem prato, adicionais nem partes de combo.")
            .When(x => x.ItemKind == OrderItemKind.FixedBeverage);

        // Combo: as escolhas de cada componente; observação e adicionais vão em cada prato.
        RuleFor(x => x.ComboId).NotNull().WithMessage("Escolha o combo.").When(x => x.ItemKind == OrderItemKind.Combo);
        RuleFor(x => x.Notes).Null().WithMessage("A observação do combo vai em cada prato.").When(x => x.ItemKind == OrderItemKind.Combo);
        RuleFor(x => x).Must(x => x.DishId is null && x.DishSizeId is null && x.BeverageSizeId is null && x.BeverageFlavorId is null && x.GroupAddons is not { Count: > 0 })
            .OverridePropertyName("itemKind").WithMessage("As escolhas do combo vão em parts.")
            .When(x => x.ItemKind == OrderItemKind.Combo);
        RuleFor(x => x.Parts).Must(p => p is null || p.Count <= 10).WithMessage("Até 10 componentes por combo.")
            .When(x => x.ItemKind == OrderItemKind.Combo);
        RuleForEach(x => x.Parts).ChildRules(part =>
            {
                part.RuleFor(p => p.Notes).MaximumLength(PublicOrderLimits.NotesMaxLength);
                part.RuleFor(p => p.GroupAddons).Must(a => a is null || a.Count <= 10).WithMessage("Até 10 adicionais por prato.");
                part.RuleForEach(p => p.GroupAddons).ChildRules(a => a.RuleFor(y => y.Quantity).InclusiveBetween(1, PublicOrderLimits.MaxAddonQuantity)
                    .WithMessage($"Deve ser entre 1 e {PublicOrderLimits.MaxAddonQuantity}."));
            })
            .When(x => x.ItemKind == OrderItemKind.Combo);
    }
}
