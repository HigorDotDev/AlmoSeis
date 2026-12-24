/** Banco de itens prontos (ADR-0064, 06 §6.5): regras da tela, sem React. */
import type { ImportStarterItemsBody, MoneyString, StarterItem, StarterKind, StarterSection } from '@/api/types';
import type { ItemPhotoKind } from '@/components/ui';
import { toCents } from '@/lib/money';

/** Limite do servidor por importação. */
export const MAX_ITEMS = 200;

/** Preço por código de item, ou por código de **seção** quando o preço é um só (tamanho da bebida). */
export type Prices = Record<string, MoneyString>;

export const PHOTO_KINDS: Record<StarterKind, ItemPhotoKind> = { CATEGORY: 'dish', ADDON: 'addon', BEVERAGE: 'beverage', MAIN_DISH: 'dish', SIDE_DISH: 'side' };

/** Só o que combina com os rótulos, ou tudo. O que já foi escolhido nunca some da lista. */
export function visibleSections(sections: readonly StarterSection[], showAll: boolean, selected: ReadonlySet<string>): StarterSection[] {
  return sections
    .map((s) => ({ ...s, items: showAll ? s.items : s.items.filter((i) => i.isSuggested || selected.has(i.code)) }))
    .filter((s) => s.items.length > 0);
}

export function hasHiddenItems(sections: readonly StarterSection[]): boolean {
  return sections.some((s) => s.items.some((i) => !i.isSuggested));
}

/** Seções com pelo menos um item escolhido, só com os escolhidos. */
export function pickedSections(sections: readonly StarterSection[], selected: ReadonlySet<string>): StarterSection[] {
  return sections.map((s) => ({ ...s, items: s.items.filter((i) => !i.isAdded && selected.has(i.code)) })).filter((s) => s.items.length > 0);
}

/** A seção pede algum preço? O tamanho de bebida que já existe usa o preço dele. */
export function asksPrice(section: StarterSection): boolean {
  return section.priceRule !== 'NONE' && section.currentPrice === null;
}

export function priceKey(section: StarterSection, item: StarterItem): string {
  return section.priceScope === 'SECTION' ? section.code : item.code;
}

/** Erros por chave de preço. Adicional pode ser grátis, mas de propósito: em branco não passa. */
export function priceErrors(picked: readonly StarterSection[], prices: Prices): Record<string, string> {
  const errors: Record<string, string> = {};
  for (const s of picked) {
    if (!asksPrice(s) || s.priceRule !== 'REQUIRED') continue;
    for (const i of s.items) {
      const key = priceKey(s, i);
      const price = prices[key];
      if (price === undefined || (s.kind === 'BEVERAGE' && toCents(price) === 0)) errors[key] = 'Informe o preço.';
    }
  }
  return errors;
}

/** Corpo na ordem do banco. Prato principal com preço zerado vai sem preço. */
export function importBody(picked: readonly StarterSection[], prices: Prices, sellBeveragesOnSite: boolean): ImportStarterItemsBody {
  return {
    items: picked.flatMap((s) =>
      s.items.map((i) => {
        const price = asksPrice(s) ? (prices[priceKey(s, i)] ?? null) : null;
        return { code: i.code, price: s.priceRule === 'OPTIONAL' && price !== null && toCents(price) === 0 ? null : price };
      }),
    ),
    sellBeveragesOnSite,
  };
}

/** Bebida nova no cardápio fixo: só ela tem a pergunta "vender no site" (ADR-0064 item 17). */
export function asksSiteSale(picked: readonly StarterSection[]): boolean {
  return picked.some((s) => s.target === 'FIXED_MENU' && s.kind === 'BEVERAGE' && s.currentPrice === null);
}

/** `items[3].price` do servidor → chave de preço na tela. */
export function serverPriceErrors(picked: readonly StarterSection[], errors: Record<string, string[]>): Record<string, string> {
  const flat = picked.flatMap((s) => s.items.map((i) => priceKey(s, i)));
  const out: Record<string, string> = {};
  for (const [field, messages] of Object.entries(errors)) {
    const index = /^items\[(\d+)\]\.price$/.exec(field)?.[1];
    const key = index === undefined ? undefined : flat[Number(index)];
    if (key && messages[0]) out[key] = messages[0];
  }
  return out;
}

export function importedText(created: number): string {
  if (created === 0) return 'Esses itens já estavam no cardápio.';
  return created === 1 ? '1 item adicionado ao cardápio.' : `${created} itens adicionados ao cardápio.`;
}
