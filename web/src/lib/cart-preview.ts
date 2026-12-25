import type { PublicFixedMenu, PublicMenu } from './api/types';
import { isFixedLine, type Cart, type CartLine, type FixedLine, type GroupAddon } from './cart';
import { addonOptionsFor, beverageName, componentLabel, indexFixedMenu, type Catalog } from './fixed-menu';
import { parseMoney, type Cents } from './money';

/**
 * A prévia do preço segue o ADR-0020: marmita = (tamanho + Σ adicionais) × quantidade; bebida = preço × quantidade.
 * Cardápio fixo (EP-003 fatia 5, ADR-0058 item 9): prato = (preço + Σ adicionais) × quantidade; bebida = (tamanho +
 * acréscimo do sabor) × quantidade; combo = (preço do combo + Σ adicionais das partes × quantidade do componente +
 * acréscimos de sabor × quantidade do componente) × quantidade. Tudo em centavos. **O valor oficial é o do servidor**
 * (ADR-0044 item 21): a prévia vira o `expectedTotal`, e se divergir a API responde `409 CartChanged`.
 */

export interface LinePreview {
  lineId: string;
  /** Preço de uma unidade (marmita: tamanho + adicionais; combo: combo + adicionais + acréscimos). */
  unitCents: Cents;
  lineCents: Cents;
  /** Algum item da linha saiu do cardápio ou acabou. */
  unavailable: boolean;
  /** Falta uma escolha obrigatória (tamanho ou sabor que o cardápio passou a exigir). */
  incomplete?: boolean;
  title: string;
  details: string[];
}

export interface CartPreview {
  lines: LinePreview[];
  itemsCents: Cents;
  deliveryFeeCents: Cents;
  totalCents: Cents;
  hasUnavailable: boolean;
}

/** O cardápio do dia sozinho (EP-002) ou os dois cardápios (`catalogOf`). */
export type CatalogSource = Catalog | PublicMenu | null;

function toCatalog(source: CatalogSource): Catalog {
  if (!source) return { menu: null, fixedMenu: null };
  return 'marmitaSizes' in source ? { menu: source, fixedMenu: null } : source;
}

function byId<T extends { productId: string }>(list: T[]): Map<string, T> {
  return new Map(list.map((x) => [x.productId, x]));
}

const missing = (lineId: string, title: string): LinePreview => ({
  lineId,
  unitCents: 0,
  lineCents: 0,
  unavailable: true,
  title,
  details: [],
});

export function previewLine(line: CartLine, source: CatalogSource): LinePreview {
  const catalog = toCatalog(source);
  if (isFixedLine(line)) {
    return catalog.fixedMenu ? previewFixedLine(line, catalog.fixedMenu) : missing(line.id, 'Item indisponível');
  }
  const menu = catalog.menu;
  if (!menu) return missing(line.id, line.kind === 'MARMITA' ? 'Marmita indisponível' : 'Bebida indisponível');

  if (line.kind === 'BEVERAGE') {
    const product = menu.beverages.find((b) => b.productId === line.productId);
    if (!product) return missing(line.id, 'Bebida indisponível');
    const unit = parseMoney(product.price);
    return {
      lineId: line.id,
      unitCents: unit,
      lineCents: unit * line.quantity,
      unavailable: !product.isAvailable,
      title: product.name,
      details: [],
    };
  }

  const size = menu.marmitaSizes.find((s) => s.id === line.sizeId);
  const mains = byId(menu.mainDishes);
  const sides = byId(menu.sideDishes);
  const addons = byId(menu.addons);
  let unavailable = !size;
  let unit = size ? parseMoney(size.price) : 0;
  const details: string[] = [];

  const mainNames = line.mainDishIds.map((id) => {
    const dish = mains.get(id);
    if (!dish || !dish.isAvailable) unavailable = true;
    return dish?.name ?? 'Prato indisponível';
  });
  if (line.mainDishIds.length === 0) unavailable = true;
  if (mainNames.length) details.push(mainNames.join(', '));

  const sideNames = line.sideDishIds.map((id) => {
    const dish = sides.get(id);
    if (!dish || !dish.isAvailable) unavailable = true;
    return dish?.name ?? 'Acompanhamento indisponível';
  });
  if (sideNames.length) details.push(sideNames.join(', '));

  for (const addon of line.addons) {
    const product = addons.get(addon.productId);
    if (!product || !product.isAvailable) {
      unavailable = true;
      details.push(`${addon.quantity}× ${product?.name ?? 'Adicional indisponível'}`);
      continue;
    }
    unit += parseMoney(product.price) * addon.quantity;
    details.push(`${addon.quantity}× ${product.name}`);
  }
  if (line.notes.trim()) details.push(`Obs.: ${line.notes.trim()}`);

  return {
    lineId: line.id,
    unitCents: unit,
    lineCents: unit * line.quantity,
    unavailable,
    title: size ? `Marmita ${size.name}` : 'Tamanho indisponível',
    details,
  };
}

/** Σ preço × quantidade dos adicionais de grupo; opção fora dos grupos permitidos → indisponível. */
function groupAddonsCents(
  addons: GroupAddon[],
  allowed: ReturnType<typeof addonOptionsFor>,
  details: string[],
  prefix = '',
): { cents: Cents; unavailable: boolean } {
  let cents = 0;
  let unavailable = false;
  for (const a of addons) {
    const option = allowed.get(a.optionId);
    if (!option) {
      unavailable = true;
      details.push(`${prefix}+ ${a.quantity}× Adicional indisponível`);
      continue;
    }
    cents += parseMoney(option.price) * a.quantity;
    details.push(`${prefix}+ ${a.quantity}× ${option.name}`);
  }
  return { cents, unavailable };
}

function previewFixedLine(line: FixedLine, fixedMenu: PublicFixedMenu): LinePreview {
  const index = indexFixedMenu(fixedMenu);
  const details: string[] = [];

  if (line.kind === 'FIXED_DISH') {
    // Pausado ou fora do site não vem no cardápio (§6.19): some da página e a linha fica indisponível.
    const dish = index.dishes.get(line.dishId);
    if (!dish) return missing(line.id, 'Prato indisponível');
    let unavailable = false;
    let incomplete = false;
    let unit = 0;
    let title = dish.name;
    if (dish.hasSizes) {
      const size = dish.sizes.find((s) => s.id === line.sizeId);
      if (!line.sizeId) incomplete = true;
      else if (!size) unavailable = true;
      else {
        unit = parseMoney(size.price);
        title = `${dish.name} ${size.name}`;
      }
    } else if (line.sizeId || !dish.price) {
      unavailable = true;
    } else {
      unit = parseMoney(dish.price);
    }
    const addons = groupAddonsCents(line.addons, addonOptionsFor(dish.addonGroupIds, index), details);
    unit += addons.cents;
    if (line.notes.trim()) details.push(`Obs.: ${line.notes.trim()}`);
    return {
      lineId: line.id,
      unitCents: unit,
      lineCents: unit * line.quantity,
      unavailable: unavailable || addons.unavailable,
      incomplete,
      title,
      details,
    };
  }

  if (line.kind === 'FIXED_BEVERAGE') {
    const found = index.beverageSizes.get(line.sizeId);
    if (!found) return missing(line.id, 'Bebida indisponível');
    const { type, size } = found;
    let unit = parseMoney(size.price);
    let unavailable = false;
    let incomplete = false;
    let flavorName: string | null = null;
    if (size.flavors.length === 0) {
      if (line.flavorId) unavailable = true;
    } else if (!line.flavorId) {
      incomplete = true;
    } else {
      const flavor = size.flavors.find((f) => f.id === line.flavorId);
      if (!flavor) unavailable = true;
      else {
        unit += parseMoney(flavor.extraPrice);
        flavorName = flavor.name;
      }
    }
    return {
      lineId: line.id,
      unitCents: unit,
      lineCents: unit * line.quantity,
      unavailable,
      incomplete,
      title: beverageName(type.name, size.name, flavorName),
      details,
    };
  }

  const combo = index.combos.get(line.comboId);
  if (!combo) return missing(line.id, 'Combo indisponível');
  let unit = parseMoney(combo.price);
  let unavailable = line.parts.some((p) => !combo.components.some((c) => c.id === p.componentId));
  let incomplete = false;
  const parts = new Map(line.parts.map((p) => [p.componentId, p]));
  for (const c of combo.components) {
    const part = parts.get(c.id);
    const label = componentLabel(c);
    if (c.kind === 'DISH') {
      details.push(label);
      if (part) {
        const addons = groupAddonsCents(part.addons, addonOptionsFor(c.addonGroupIds, index), details, '  ');
        // ADR-0058 item 9: o adicional da parte conta por unidade do componente.
        unit += addons.cents * c.quantity;
        if (addons.unavailable || part.flavorId) unavailable = true;
        if (part.notes.trim()) details.push(`  Obs.: ${part.notes.trim()}`);
      }
      continue;
    }
    if (part && (part.addons.length > 0 || part.notes.trim())) unavailable = true;
    if (c.flavors.length === 0) {
      if (part?.flavorId) unavailable = true;
      details.push(label);
      continue;
    }
    const flavor = part?.flavorId ? c.flavors.find((f) => f.id === part.flavorId) : undefined;
    if (!part?.flavorId) incomplete = true;
    else if (!flavor) unavailable = true;
    else unit += parseMoney(flavor.extraPrice) * c.quantity;
    details.push(flavor ? `${label} · ${flavor.name}` : label);
  }
  return { lineId: line.id, unitCents: unit, lineCents: unit * line.quantity, unavailable, incomplete, title: combo.name, details };
}

export function previewCart(cart: Cart, source: CatalogSource, deliveryFeeCents: Cents = 0): CartPreview {
  const lines = cart.lines.map((l) => previewLine(l, source));
  const itemsCents = lines.reduce((sum, l) => sum + l.lineCents, 0);
  return {
    lines,
    itemsCents,
    deliveryFeeCents,
    totalCents: itemsCents + deliveryFeeCents,
    hasUnavailable: lines.some((l) => l.unavailable),
  };
}
