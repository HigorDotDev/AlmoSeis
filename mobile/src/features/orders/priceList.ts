/**
 * Catálogo visto pela tabela de preços do pedido (ADR-0057 itens 6 e 8): num pedido `SITE`, o que vende no site custa o
 * preço de site, também nos itens incluídos depois pelo app. O resto, e os adicionais, custam o de balcão. O preço certo
 * já entra em `price`/`defaultPrice`, então prévia, botões e confirmação mostram o mesmo valor que o servidor cobra.
 */
import type { FixedMenu, MarmitaSize, MoneyString, PriceList, Product } from '@/api/types';

const onSite = <T extends { price: MoneyString | null; sellsOnSite: boolean; sitePrice: MoneyString | null }>(item: T): T =>
  item.sellsOnSite && item.sitePrice !== null ? { ...item, price: item.sitePrice } : item;

export function sizesAt(sizes: MarmitaSize[], list: PriceList | undefined): MarmitaSize[] {
  return list === 'SITE' ? sizes.map(onSite) : sizes;
}

export function productsAt(products: Product[], list: PriceList | undefined): Product[] {
  if (list !== 'SITE') return products;
  return products.map((p) => (p.kind === 'BEVERAGE' && p.isVisibleOnPage && p.sitePrice !== null ? { ...p, defaultPrice: p.sitePrice } : p));
}

export function fixedMenuAt(menu: FixedMenu, list: PriceList | undefined): FixedMenu {
  if (list !== 'SITE') return menu;
  return {
    ...menu,
    dishes: menu.dishes.map((d) => ({ ...onSite(d), sizes: d.sizes.map(onSite) })),
    beverageTypes: menu.beverageTypes.map((t) => ({ ...t, sizes: t.sizes.map(onSite) })),
    combos: menu.combos.map(onSite),
  };
}
