import type { PublicLimits } from './api/types';
import { cartOrderType, DEFAULT_LIMITS, dishAndComboCount, isMixedCart, marmitaCount, type Cart, type CartLine, type GroupAddon } from './cart';
import { previewLine, type CatalogSource } from './cart-preview';
import { MAX_ADDON_OPTIONS_PER_DISH } from './fixed-menu';

export type CartIssue =
  | { code: 'EMPTY' }
  | { code: 'MIXED_TYPES' }
  | { code: 'NO_MARMITA' }
  | { code: 'TOO_MANY_MARMITAS'; max: number }
  | { code: 'NO_DISH_OR_COMBO' }
  | { code: 'TOO_MANY_DISHES'; max: number }
  | { code: 'TOO_MANY_LINES'; max: number }
  | { code: 'QUANTITY_OUT_OF_RANGE'; lineId: string; max: number }
  | { code: 'MISSING_MAIN_DISH'; lineId: string }
  | { code: 'NOTES_TOO_LONG'; lineId: string; max: number }
  | { code: 'ADDONS_OUT_OF_RANGE'; lineId: string; max: number }
  | { code: 'INCOMPLETE'; lineId: string }
  | { code: 'UNAVAILABLE'; lineId: string };

function lineNotes(line: CartLine): string[] {
  if (line.kind === 'MARMITA' || line.kind === 'FIXED_DISH') return [line.notes];
  if (line.kind === 'COMBO') return line.parts.map((p) => p.notes);
  return [];
}

function lineGroupAddons(line: CartLine): GroupAddon[][] {
  if (line.kind === 'FIXED_DISH') return [line.addons];
  if (line.kind === 'COMBO') return line.parts.map((p) => p.addons);
  return [];
}

/** As regras de formato da API (§6.19, checagem 1; lanchonete: Q-318) conferidas antes do envio. */
export function validateCart(cart: Cart, source: CatalogSource, limits: PublicLimits = DEFAULT_LIMITS): CartIssue[] {
  const issues: CartIssue[] = [];
  if (cart.lines.length === 0) return [{ code: 'EMPTY' }];
  if (isMixedCart(cart)) issues.push({ code: 'MIXED_TYPES' });
  if (cartOrderType(cart) === 'A_LA_CARTE') {
    const dishes = dishAndComboCount(cart);
    if (dishes === 0) issues.push({ code: 'NO_DISH_OR_COMBO' });
    if (dishes > limits.maxDishesAndCombos) issues.push({ code: 'TOO_MANY_DISHES', max: limits.maxDishesAndCombos });
  } else {
    const marmitas = marmitaCount(cart);
    if (marmitas === 0) issues.push({ code: 'NO_MARMITA' });
    if (marmitas > limits.maxMarmitas) issues.push({ code: 'TOO_MANY_MARMITAS', max: limits.maxMarmitas });
  }
  if (cart.lines.length > limits.maxLines) issues.push({ code: 'TOO_MANY_LINES', max: limits.maxLines });
  for (const line of cart.lines) {
    if (line.quantity < 1 || line.quantity > limits.maxQuantityPerLine) {
      issues.push({ code: 'QUANTITY_OUT_OF_RANGE', lineId: line.id, max: limits.maxQuantityPerLine });
    }
    if (line.kind === 'MARMITA' && line.mainDishIds.length === 0) issues.push({ code: 'MISSING_MAIN_DISH', lineId: line.id });
    if (lineNotes(line).some((n) => n.length > limits.notesMaxLength)) {
      issues.push({ code: 'NOTES_TOO_LONG', lineId: line.id, max: limits.notesMaxLength });
    }
    const outOfRange = lineGroupAddons(line).some(
      (list) => list.length > MAX_ADDON_OPTIONS_PER_DISH || list.some((a) => a.quantity < 1 || a.quantity > limits.maxAddonQuantity),
    );
    if (outOfRange) issues.push({ code: 'ADDONS_OUT_OF_RANGE', lineId: line.id, max: limits.maxAddonQuantity });
    const preview = previewLine(line, source);
    if (preview.unavailable) issues.push({ code: 'UNAVAILABLE', lineId: line.id });
    else if (preview.incomplete) issues.push({ code: 'INCOMPLETE', lineId: line.id });
  }
  return issues;
}

export function describeIssue(issue: CartIssue): string {
  switch (issue.code) {
    case 'EMPTY':
      return 'Seu pedido está vazio.';
    case 'MIXED_TYPES':
      return 'O carrinho aceita um tipo de pedido por vez: envie as marmitas e os lanches em pedidos separados.';
    case 'NO_MARMITA':
      return 'O pedido precisa ter pelo menos 1 marmita.';
    case 'TOO_MANY_MARMITAS':
      return `Pela página dá para pedir até ${issue.max} marmitas. Para mais, fale com o restaurante.`;
    case 'NO_DISH_OR_COMBO':
      return 'O pedido precisa ter pelo menos 1 prato ou combo (só bebidas não dá).';
    case 'TOO_MANY_DISHES':
      return `Pela página dá para pedir até ${issue.max} pratos e combos. Para mais, fale com o restaurante.`;
    case 'TOO_MANY_LINES':
      return `O pedido pode ter até ${issue.max} itens diferentes. Para mais, fale com o restaurante.`;
    case 'QUANTITY_OUT_OF_RANGE':
      return `A quantidade de cada item vai de 1 a ${issue.max}.`;
    case 'MISSING_MAIN_DISH':
      return 'Escolha pelo menos 1 prato em cada marmita.';
    case 'NOTES_TOO_LONG':
      return `A observação pode ter até ${issue.max} caracteres.`;
    case 'ADDONS_OUT_OF_RANGE':
      return `Cada adicional vai de 1 a ${issue.max}, com até ${MAX_ADDON_OPTIONS_PER_DISH} adicionais diferentes por prato.`;
    case 'INCOMPLETE':
      return 'Falta escolher o tamanho ou o sabor deste item. Tire-o do pedido e escolha de novo.';
    case 'UNAVAILABLE':
      return 'Um item do seu pedido acabou. Tire-o do pedido para continuar.';
  }
}
