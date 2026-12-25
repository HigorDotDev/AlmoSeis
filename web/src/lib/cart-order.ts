import type { ComboPartInput, GroupAddonInput, RecalculatedCart, WebOrderItemInput } from './api/types';
import { isFixedLine, type Cart, type CartLine, type FixedLine, type GroupAddon } from './cart';
import type { CartPreview } from './cart-preview';
import { toApiMoney } from './money';
import { blankToNull } from './strings';

const toGroupAddons = (addons: GroupAddon[]): GroupAddonInput[] =>
  addons.filter((a) => a.quantity > 0).map((a) => ({ addonOptionId: a.optionId, quantity: a.quantity }));

function toFixedOrderItem(line: FixedLine): WebOrderItemInput {
  switch (line.kind) {
    case 'FIXED_DISH':
      return {
        itemKind: 'FIXED_DISH',
        dishId: line.dishId,
        dishSizeId: line.sizeId,
        quantity: line.quantity,
        notes: blankToNull(line.notes),
        groupAddons: toGroupAddons(line.addons),
      };
    case 'FIXED_BEVERAGE':
      return {
        itemKind: 'FIXED_BEVERAGE',
        beverageSizeId: line.sizeId,
        beverageFlavorId: line.flavorId,
        quantity: line.quantity,
        notes: null,
      };
    case 'COMBO':
      return {
        itemKind: 'COMBO',
        comboId: line.comboId,
        quantity: line.quantity,
        notes: null,
        // Parte de bebida: só o sabor; parte de prato: observação e adicionais (§6.19).
        parts: line.parts.map(
          (p): ComboPartInput =>
            p.flavorId
              ? { comboComponentId: p.componentId, beverageFlavorId: p.flavorId, notes: null, groupAddons: null }
              : { comboComponentId: p.componentId, beverageFlavorId: null, notes: blankToNull(p.notes), groupAddons: toGroupAddons(p.addons) },
        ),
      };
  }
}

/** Linhas do carrinho → `items` do `POST /orders`, na mesma ordem (o `CartChanged` responde por índice). */
export function toOrderItems(cart: Cart): WebOrderItemInput[] {
  return cart.lines.map((line): WebOrderItemInput => {
    if (isFixedLine(line)) return toFixedOrderItem(line);
    return line.kind === 'MARMITA'
      ? {
          itemKind: 'MARMITA',
          marmitaSizeId: line.sizeId,
          productId: null,
          quantity: line.quantity,
          mainDishProductIds: [...line.mainDishIds],
          sideDishProductIds: [...line.sideDishIds],
          addons: line.addons.filter((a) => a.quantity > 0).map((a) => ({ productId: a.productId, quantity: a.quantity })),
          notes: blankToNull(line.notes),
        }
      : {
          itemKind: 'BEVERAGE',
          marmitaSizeId: null,
          productId: line.productId,
          quantity: line.quantity,
          mainDishProductIds: null,
          sideDishProductIds: null,
          addons: null,
          notes: null,
        };
  });
}

export function expectedTotal(preview: CartPreview): string {
  return toApiMoney(preview.totalCents);
}

/**
 * Aplica o carrinho recalculado do `409 CartChanged` (§6.19): tira as linhas indisponíveis (por índice) e, nas que
 * ficam, os acompanhamentos e adicionais que saíram (`unavailableProductIds`). Marmita que perde todos os pratos sai.
 * Cardápio fixo: sai a linha cujo prato, tamanho, bebida, sabor ou combo saiu (o sabor é escolha obrigatória); os
 * adicionais que saíram são tirados do prato e das partes do combo.
 */
export function applyCartChanged(cart: Cart, recalculated: RecalculatedCart, sentLineIds: string[]): Cart {
  // O `index` da API é a posição no carrinho **enviado**; o de agora pode ter mudado (outra aba, item removido).
  const unavailableIds = new Set(recalculated.items.filter((i) => !i.available).map((i) => sentLineIds[i.index]));
  const gone = new Set(recalculated.unavailableProductIds);
  const lines: CartLine[] = [];
  cart.lines.forEach((line) => {
    if (unavailableIds.has(line.id)) return;
    switch (line.kind) {
      case 'FIXED_DISH':
        if (gone.has(line.dishId) || (line.sizeId && gone.has(line.sizeId))) return;
        lines.push({ ...line, addons: line.addons.filter((a) => !gone.has(a.optionId)) });
        return;
      case 'FIXED_BEVERAGE':
        if (!gone.has(line.sizeId) && !(line.flavorId && gone.has(line.flavorId))) lines.push(line);
        return;
      case 'COMBO':
        if (gone.has(line.comboId) || line.parts.some((p) => p.flavorId && gone.has(p.flavorId))) return;
        lines.push({
          ...line,
          parts: line.parts
            .map((p) => ({ ...p, addons: p.addons.filter((a) => !gone.has(a.optionId)) }))
            .filter((p) => p.flavorId || p.addons.length > 0 || p.notes.trim()),
        });
        return;
      case 'BEVERAGE':
        if (!gone.has(line.productId)) lines.push(line);
        return;
      case 'MARMITA': {
        const mainDishIds = line.mainDishIds.filter((id) => !gone.has(id));
        if (mainDishIds.length === 0 || gone.has(line.sizeId)) return;
        lines.push({
          ...line,
          mainDishIds,
          sideDishIds: line.sideDishIds.filter((id) => !gone.has(id)),
          addons: line.addons.filter((a) => !gone.has(a.productId)),
        });
      }
    }
  });
  return { lines };
}
