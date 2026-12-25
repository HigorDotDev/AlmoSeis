/** Subtela `orders/[id]/add-items` (08 §8.9). */
import { router, Stack } from 'expo-router';
import { useMemo, useState } from 'react';

import type { NewItemInput, Order } from '@/api/types';
import {
  Banner,
  Button,
  Chip,
  ConfirmDialog,
  IconButton,
  QuantityStepper,
  Row,
  Screen,
  Section,
  Text,
} from '@/components/ui';
import { useMarmitaSizes, useProducts } from '@/features/catalog/hooks';
import { useDraft } from '@/features/drafts/useDraft';
import { useCurrentMenu } from '@/features/menu/hooks';
import { formatBRL, toCents } from '@/lib/money';
import { useIsOnline } from '@/stores/connectivity';

import {
  beverageItems,
  beverageLines,
  marmitaLineCents,
  marmitaLineItem,
  marmitaLineLabel,
  pfLineCents,
  pfLineItem,
  priceBook,
  type MarmitaLine,
  type PfLine,
} from '../compose';
import { AddonPicker, BeverageGrid, DraftOffer } from '../formParts';
import { productsAt, sizesAt } from '../priceList';
import { useAddItems } from '../hooks';
import { isDispatched } from '../fulfillment';
import { MarmitaBuilderSheet } from '../MarmitaBuilderSheet';
import { AddALaCarteItems } from './AddALaCarteItems';
import { newKey } from '@/lib/ids';
import { useOrderConflict } from '../useOrderConflict';
import { OrderLoading, useLoadedOrder } from './loadedOrder';

interface AddItemsForm {
  marmitas: MarmitaLine[];
  pfs: PfLine[];
  beverages: Record<string, number>;
  /** Adicionais em linhas já existentes: itemId → adicionais. */
  addons: Record<string, { productId: string; quantity: number }[]>;
}

/** Várias inclusões numa só confirmação (RN-012.3). */
export function AddItemsScreen() {
  const order = useLoadedOrder();
  if (!order.data) return <OrderLoading query={order} />;
  // Comanda à la carte: só o cardápio fixo (ADR-0058 item 3).
  if (order.data.orderType === 'A_LA_CARTE') return <AddALaCarteItems order={order.data} />;
  return <AddItems order={order.data} />;
}

function AddItems({ order: o }: { order: Order }) {
  const online = useIsOnline();
  const products = useProducts();
  const sizes = useMarmitaSizes();
  const menuType = o.orderType === 'PF' ? 'PF' : 'MARMITA';
  const menu = useCurrentMenu(menuType, o.orderType !== 'KILO');
  const draft = useDraft<AddItemsForm>('ADD_ITEMS', o.id);
  const [form, setForm] = useState<AddItemsForm>({ marmitas: [], pfs: [], beverages: {}, addons: {} });
  const [builder, setBuilder] = useState(false);
  const [addonFor, setAddonFor] = useState<string | null>(null);
  const [confirm, setConfirm] = useState(false);
  const conflict = useOrderConflict();
  const pricedSizes = useMemo(() => sizesAt(sizes.data ?? [], o.priceList), [sizes.data, o.priceList]);
  const pricedProducts = useMemo(() => productsAt(products.data ?? [], o.priceList), [products.data, o.priceList]);
  const book = useMemo(() => priceBook(pricedSizes, pricedProducts, menu.data?.menu), [pricedSizes, pricedProducts, menu.data]);
  const beverages = pricedProducts.filter((p) => p.kind === 'BEVERAGE' && p.isActive && p.isAvailable);
  const addons = pricedProducts.filter((p) => p.kind === 'ADDON' && p.isActive && p.isAvailable);

  const update = (next: AddItemsForm) => {
    setForm(next);
    draft.save(next);
  };

  const items: NewItemInput[] = [
    ...form.marmitas.map(marmitaLineItem),
    ...form.pfs.map(pfLineItem),
    ...beverageItems(form.beverages),
    ...Object.entries(form.addons).flatMap(([parentOrderItemId, list]) =>
      list.filter((a) => a.quantity > 0).map((a) => ({ itemKind: 'ADDON' as const, parentOrderItemId, productId: a.productId, quantity: a.quantity, notes: null })),
    ),
  ];

  const add = useAddItems(o, draft.draftId, () => router.back());
  // ADR-0046 item 19: depois da saída, `409 OrderAlreadyDispatched`. O servidor decide; aqui só evita a viagem.
  const dispatched = isDispatched(o.fulfillmentStatus);

  const lines = [
    ...form.marmitas.map((l) => ({ label: `${l.quantity}× ${marmitaLineLabel(l, book)}`, value: formatBRL(marmitaLineCents(book, l)) })),
    ...form.pfs.map((l) => ({ label: `${l.quantity}× PF ${book.products.get(l.productId)?.name ?? '?'}`, value: formatBRL(pfLineCents(book, l)) })),
    ...beverageLines(book, form.beverages),
    ...Object.entries(form.addons).flatMap(([itemId, list]) => {
      const parent = o.items.find((i) => i.id === itemId);
      return list
        .filter((a) => a.quantity > 0)
        .map((a) => ({
          label: `+${a.quantity}× ${book.products.get(a.productId)?.name ?? '?'} em ${parent?.name ?? ''}`,
          value: formatBRL(toCents(book.products.get(a.productId)?.defaultPrice ?? '0.00') * a.quantity * (parent?.quantity ?? 1)),
        }));
    }),
  ];

  return (
    <Screen>
      <Stack.Screen options={{ title: `Adicionar itens · #${o.orderNumber}` }} />
      <DraftOffer offer={draft.offer} onResume={() => { const d = draft.resume(); if (d) setForm(d); }} onDiscard={() => void draft.discardOffer()} />
      {o.orderType === 'MARMITA' ? (
        <Section title="Marmitas" right={<Button title="Adicionar" icon="add" variant="secondary" disabled={!menu.data?.menu} onPress={() => setBuilder(true)} />}>
          {form.marmitas.map((l) => (
            <Row key={l.key} style={{ justifyContent: 'space-between' }}>
              <Text style={{ flex: 1 }}>
                {l.quantity}× {marmitaLineLabel(l, book)}
              </Text>
              <IconButton icon="trash-outline" label="Remover" onPress={() => update({ ...form, marmitas: form.marmitas.filter((x) => x.key !== l.key) })} />
            </Row>
          ))}
        </Section>
      ) : null}
      {o.orderType === 'PF' ? (
        <Section title="Pratos">
          <Row style={{ flexWrap: 'wrap' }}>
            {(menu.data?.menu?.items ?? [])
              .filter((i) => i.section === 'MAIN_DISH')
              .map((d) => (
                <Chip
                  key={d.id}
                  label={`${d.name} · ${book.pfPrices.get(d.productId) ? formatBRL(book.pfPrices.get(d.productId)!) : '—'}`}
                  disabled={!d.isAvailable}
                  strike={!d.isAvailable}
                  onPress={() => update({ ...form, pfs: [...form.pfs, { key: newKey(), productId: d.productId, quantity: 1, notes: '', addons: [] }] })}
                />
              ))}
          </Row>
          {form.pfs.map((l) => (
            <Row key={l.key} style={{ justifyContent: 'space-between' }}>
              <Text style={{ flex: 1 }}>PF {book.products.get(l.productId)?.name}</Text>
              <QuantityStepper label="Quantidade" value={l.quantity} onChange={(q) => update({ ...form, pfs: q === 0 ? form.pfs.filter((x) => x.key !== l.key) : form.pfs.map((x) => (x.key === l.key ? { ...x, quantity: q } : x)) })} />
            </Row>
          ))}
        </Section>
      ) : null}
      <Section title="Bebidas">
        <BeverageGrid beverages={beverages} value={form.beverages} onChange={(b) => update({ ...form, beverages: b })} />
      </Section>
      {o.orderType !== 'KILO' && addons.length ? (
        <Section title="Adicionais em itens do pedido">
          <Row style={{ flexWrap: 'wrap' }}>
            {o.items
              .filter((i) => i.itemKind === 'MARMITA' || i.itemKind === 'PF')
              .map((i) => (
                <Chip key={i.id} label={`${i.quantity}× ${i.name}`} selected={addonFor === i.id} onPress={() => setAddonFor(addonFor === i.id ? null : i.id)} />
              ))}
          </Row>
          {addonFor ? <AddonPicker addons={addons} value={form.addons[addonFor] ?? []} onChange={(list) => update({ ...form, addons: { ...form.addons, [addonFor]: list } })} /> : null}
        </Section>
      ) : null}
      {dispatched ? <Banner tone="warning" text="Este pedido já saiu (ou foi retirado). Para incluir itens, crie outro pedido." /> : null}
      {add.error ? <Banner tone="danger" text={add.error} /> : null}
      {add.state === 'unknown' ? <Banner tone="warning" text="Não sabemos se os itens foram incluídos. Verificando…" /> : null}
      <Button title={`Incluir ${items.length} ${items.length === 1 ? 'item' : 'itens'}`} disabled={items.length === 0 || !online || add.state === 'unknown' || dispatched} onPress={() => setConfirm(true)} />

      <MarmitaBuilderSheet
        key={builder ? 'open' : 'closed'}
        visible={builder}
        initial={null}
        sizes={pricedSizes}
        menu={menu.data?.menu ?? null}
        addons={addons}
        onSave={(line) => update({ ...form, marmitas: [...form.marmitas, line] })}
        onClose={() => setBuilder(false)}
      />
      <ConfirmDialog
        visible={confirm}
        title={`Incluir no pedido #${o.orderNumber}?`}
        lines={lines}
        confirmLabel="Incluir itens"
        {...add.dialog}
        onCancel={() => setConfirm(false)}
        onConfirm={async () => {
          await draft.flush(form);
          const outcome = await add.run({ items, version: o.version });
          conflict.check(outcome);
          if (outcome.kind !== 'unknown' && outcome.kind !== 'ignored') setConfirm(false);
        }}
      />
      {conflict.sheet}
    </Screen>
  );
}
