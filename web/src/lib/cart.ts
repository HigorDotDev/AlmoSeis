import type { PublicLimits, StoreSection } from './api/types';

/**
 * Carrinho da página (só no navegador, ADR-0052). A prévia do preço está em `cart-preview.ts`, as regras conferidas
 * antes do envio em `cart-validation.ts` e o corpo do pedido em `cart-order.ts`.
 *
 * Um tipo de pedido por vez (Q-317): `MARMITA` (marmitas e bebidas do cardápio do dia) ou `A_LA_CARTE` (pratos,
 * bebidas e combos do cardápio fixo). O tipo sai das linhas; o formato guardado é o mesmo do EP-002, só com tipos de
 * linha novos, então carrinhos antigos de marmita continuam valendo sem migração.
 */

export interface CartAddon {
  productId: string;
  /** Quantidade por marmita. */
  quantity: number;
}

export interface MarmitaLine {
  kind: 'MARMITA';
  id: string;
  sizeId: string;
  mainDishIds: string[];
  sideDishIds: string[];
  addons: CartAddon[];
  quantity: number;
  notes: string;
}

export interface BeverageLine {
  kind: 'BEVERAGE';
  id: string;
  productId: string;
  quantity: number;
}

/** Adicional de grupo do cardápio fixo: quantidade por prato (1 a `maxAddonQuantity`). */
export interface GroupAddon {
  optionId: string;
  quantity: number;
}

export interface FixedDishLine {
  kind: 'FIXED_DISH';
  id: string;
  dishId: string;
  /** Obrigatório no prato com tamanho; `null` no prato sem tamanho. */
  sizeId: string | null;
  addons: GroupAddon[];
  quantity: number;
  notes: string;
}

export interface FixedBeverageLine {
  kind: 'FIXED_BEVERAGE';
  id: string;
  sizeId: string;
  /** Obrigatório quando o tamanho tem sabores. */
  flavorId: string | null;
  quantity: number;
}

/** Escolhas de um componente: prato → adicionais e observação; bebida → sabor. Componente sem escolha fica fora. */
export interface ComboPart {
  componentId: string;
  flavorId: string | null;
  addons: GroupAddon[];
  notes: string;
}

export interface ComboLine {
  kind: 'COMBO';
  id: string;
  comboId: string;
  quantity: number;
  parts: ComboPart[];
}

export type FixedLine = FixedDishLine | FixedBeverageLine | ComboLine;
export type CartLine = MarmitaLine | BeverageLine | FixedLine;

export interface Cart {
  lines: CartLine[];
}

export const EMPTY_CART: Cart = { lines: [] };

export const DEFAULT_LIMITS: PublicLimits = {
  maxMarmitas: 20,
  maxDishesAndCombos: 20,
  maxLines: 30,
  maxQuantityPerLine: 20,
  maxAddonQuantity: 10,
  notesMaxLength: 200,
};

export function isFixedLine(line: CartLine): line is FixedLine {
  return line.kind === 'FIXED_DISH' || line.kind === 'FIXED_BEVERAGE' || line.kind === 'COMBO';
}

/** A seção (= `orderType`) de uma linha. */
export function lineOrderType(line: CartLine): StoreSection {
  return isFixedLine(line) ? 'A_LA_CARTE' : 'MARMITA';
}

/** O tipo do carrinho (o da primeira linha); `null` vazio. */
export function cartOrderType(cart: Cart): StoreSection | null {
  return cart.lines[0] ? lineOrderType(cart.lines[0]) : null;
}

export function isMixedCart(cart: Cart): boolean {
  const type = cartOrderType(cart);
  return cart.lines.some((l) => lineOrderType(l) !== type);
}

/** Um tipo por vez (Q-317): item de outra seção com o carrinho não vazio → a página avisa e oferece esvaziar. */
export function canAddLine(cart: Cart, line: CartLine): { ok: true } | { ok: false; current: StoreSection } {
  const current = cartOrderType(cart);
  return current === null || current === lineOrderType(line) ? { ok: true } : { ok: false, current };
}

/** O que o carrinho tem, para o aviso de troca de tipo ("Seu pedido já tem marmitas"). */
export const ORDER_TYPE_TEXT: Record<StoreSection, string> = {
  MARMITA: 'marmitas',
  A_LA_CARTE: 'itens do cardápio (lanches, bebidas e combos)',
};

/** Mesma bebida (mesmo produto, ou mesmo tamanho e sabor) soma na linha que já existe. */
export function addLine(cart: Cart, line: CartLine, max = DEFAULT_LIMITS.maxQuantityPerLine): Cart {
  const existing = cart.lines.find(
    (l) =>
      (line.kind === 'BEVERAGE' && l.kind === 'BEVERAGE' && l.productId === line.productId) ||
      (line.kind === 'FIXED_BEVERAGE' && l.kind === 'FIXED_BEVERAGE' && l.sizeId === line.sizeId && l.flavorId === line.flavorId),
  );
  if (existing) return setQuantity(cart, existing.id, existing.quantity + line.quantity, max);
  return { lines: [...cart.lines, line] };
}

export function removeLine(cart: Cart, lineId: string): Cart {
  return { lines: cart.lines.filter((l) => l.id !== lineId) };
}

export function setQuantity(cart: Cart, lineId: string, quantity: number, max = DEFAULT_LIMITS.maxQuantityPerLine): Cart {
  if (quantity <= 0) return removeLine(cart, lineId);
  const q = Math.min(Math.floor(quantity), max);
  return { lines: cart.lines.map((l) => (l.id === lineId ? { ...l, quantity: q } : l)) };
}

export function marmitaCount(cart: Cart): number {
  return cart.lines.reduce((sum, l) => sum + (l.kind === 'MARMITA' ? l.quantity : 0), 0);
}

/** Pratos e combos somados (Q-318); bebidas não contam. */
export function dishAndComboCount(cart: Cart): number {
  return cart.lines.reduce((sum, l) => sum + (l.kind === 'FIXED_DISH' || l.kind === 'COMBO' ? l.quantity : 0), 0);
}

export function itemCount(cart: Cart): number {
  return cart.lines.reduce((sum, l) => sum + l.quantity, 0);
}

const isStr = (v: unknown): v is string => typeof v === 'string';
const isStrOrNull = (v: unknown) => v === null || typeof v === 'string';
const isObject = (v: unknown): v is Record<string, unknown> => !!v && typeof v === 'object';
const isGroupAddons = (v: unknown) => Array.isArray(v) && v.every((a) => isObject(a) && isStr(a.optionId) && typeof a.quantity === 'number');

/**
 * Lê um carrinho guardado, descartando o que não tiver o formato esperado. O formato é o do EP-002 com tipos de linha
 * novos (sem número de versão): carrinho antigo de marmita passa como está; linha de tipo desconhecido é descartada.
 */
export function sanitizeCart(raw: unknown): Cart {
  if (!isObject(raw) || !Array.isArray(raw.lines)) return EMPTY_CART;
  const lines = (raw.lines as unknown[]).filter((item): item is CartLine => {
    if (!isObject(item)) return false;
    const l = item;
    if (!isStr(l.id) || typeof l.quantity !== 'number') return false;
    switch (l.kind) {
      case 'BEVERAGE':
        return isStr(l.productId);
      case 'MARMITA':
        return isStr(l.sizeId) && Array.isArray(l.mainDishIds) && Array.isArray(l.sideDishIds) && Array.isArray(l.addons) && isStr(l.notes);
      case 'FIXED_DISH':
        return isStr(l.dishId) && isStrOrNull(l.sizeId) && isGroupAddons(l.addons) && isStr(l.notes);
      case 'FIXED_BEVERAGE':
        return isStr(l.sizeId) && isStrOrNull(l.flavorId);
      case 'COMBO':
        return (
          isStr(l.comboId) &&
          Array.isArray(l.parts) &&
          l.parts.every((p) => isObject(p) && isStr(p.componentId) && isStrOrNull(p.flavorId) && isGroupAddons(p.addons) && isStr(p.notes))
        );
      default:
        return false;
    }
  });
  return { lines };
}
