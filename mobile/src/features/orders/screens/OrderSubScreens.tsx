/** Subtelas de `orders/[id]` (08 §8.9): add-items, weighings, history, alerts, edit. */
import { router, Stack, useLocalSearchParams } from 'expo-router';
import { useMemo, useState } from 'react';
import { View } from 'react-native';

import { errorMessage } from '@/api/errors';
import type { NewItemInput, Order } from '@/api/types';
import {
  Banner,
  Button,
  Card,
  Chip,
  ConfirmDialog,
  ConflictSheet,
  EmptyState,
  ErrorState,
  IconButton,
  MoneyInput,
  QuantityStepper,
  Row,
  Screen,
  Section,
  SegmentedControl,
  Skeleton,
  Text,
  TextField,
  WeightInput,
  space,
} from '@/components/ui';
import { useMarmitaSizes, useProducts } from '@/features/catalog/hooks';
import { useDraft } from '@/features/drafts/useDraft';
import { useCurrentMenu } from '@/features/menu/hooks';
import { useSettings } from '@/features/session/hooks';
import { formatDateTime } from '@/lib/dates';
import { formatBRL, toCents } from '@/lib/money';
import { PHONE_ERROR, formatPhone, maskBR, phoneEdit } from '@/lib/phone';
import { gramsToKgLabel, previewKiloAmountCents } from '@/lib/weight';
import { useIsOnline } from '@/stores/connectivity';
import { useCanWrite, usePermission, useSession } from '@/stores/session';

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
import {
  changeForChangeText,
  editedTotalCents,
  expectedPaymentChangeText,
  expectedPaymentEditIssues,
  expectedPaymentPatch,
  fieldMessage,
  type ExpectedPayment,
} from '../delivery';
import { ExpectedPaymentFields } from '../deliveryComponents';
import { AddonPicker, BeverageGrid, DraftOffer } from '../formParts';
import { productsAt, sizesAt } from '../priceList';
import { summarizeOrder, useAcknowledgeAlerts, useAddItems, useAddWeighings, useOrder, useOrderAlerts, useOrderHistory, useUpdateOrder } from '../hooks';
import { isDispatched } from '../fulfillment';
import { MarmitaBuilderSheet } from '../MarmitaBuilderSheet';
import { AddALaCarteItems } from './AddALaCarteItems';
import { newKey } from '@/lib/ids';
import { hasModule } from '@/features/tenant/establishment';

function useLoadedOrder() {
  const { id } = useLocalSearchParams<{ id: string }>();
  return useOrder(id);
}

function Loading({ query }: { query: ReturnType<typeof useOrder> }) {
  if (query.isLoading) return <View style={{ padding: space.lg }}><Skeleton lines={4} /></View>;
  return <ErrorState message={errorMessage(query.error)} onRetry={() => void query.refetch()} />;
}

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
  if (!order.data) return <Loading query={order} />;
  // Comanda à la carte: só o cardápio fixo (ADR-0058 item 3).
  if (order.data.orderType === 'A_LA_CARTE') return <AddALaCarteItems order={order.data} />;
  return <AddItems order={order.data} />;
}

function AddItems({ order: o }: { order: Order }) {
  const timeZone = useSession((s) => s.me?.tenant.timeZone ?? 'America/Sao_Paulo');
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
  const [conflict, setConflict] = useState<Order | null>(null);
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
      <DraftOffer offer={draft.offer} timeZone={timeZone} onResume={() => { const d = draft.resume(); if (d) setForm(d); }} onDiscard={() => void draft.discardOffer()} />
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
          if (outcome.kind === 'conflict') setConflict(outcome.current as Order);
          if (outcome.kind !== 'unknown' && outcome.kind !== 'ignored') setConfirm(false);
        }}
      />
      <ConflictSheet visible={conflict !== null} summary={conflict ? summarizeOrder(conflict) : []} onClose={() => setConflict(null)} onRedo={() => setConflict(null)} />
    </Screen>
  );
}

/** Pesagens adicionais de uma comanda de quilo. */
export function WeighingsScreen() {
  const order = useLoadedOrder();
  const settings = useSettings();
  const online = useIsOnline();
  const [weighings, setWeighings] = useState<number[]>([]);
  const [grams, setGrams] = useState<number | null>(null);
  const [inputKey, setInputKey] = useState(0);
  const [confirm, setConfirm] = useState(false);
  const [conflict, setConflict] = useState<Order | null>(null);
  const canEdit = useCanWrite('orders.edit');
  const add = useAddWeighings(order.data, () => router.back());
  if (!order.data) return <Loading query={order} />;
  const o = order.data;
  const price = settings.data?.kiloPricePerKg ?? null;

  return (
    <Screen>
      <Stack.Screen options={{ title: `Pesagem · #${o.orderNumber}` }} />
      {!price ? <Banner tone="warning" text="Configure o preço do quilo." /> : <Text muted>Preço vigente: {formatBRL(price)}/kg</Text>}
      <WeightInput key={inputKey} label="Peso no prato" onChange={setGrams} autoFocus />
      <Button
        title="Adicionar"
        variant="secondary"
        disabled={grams === null}
        onPress={() => {
          setWeighings([...weighings, grams!]);
          setGrams(null);
          setInputKey((k) => k + 1);
        }}
      />
      {weighings.map((g, i) => (
        <Row key={`${g}-${i}`} style={{ justifyContent: 'space-between' }}>
          <Text>{gramsToKgLabel(g)}</Text>
          <Text>{price ? formatBRL(previewKiloAmountCents(g, price)) : '—'}</Text>
          <IconButton icon="trash-outline" label="Remover" onPress={() => setWeighings(weighings.filter((_, j) => j !== i))} />
        </Row>
      ))}
      {add.error ? <Banner tone="danger" text={add.error} /> : null}
      {add.state === 'unknown' ? <Banner tone="warning" text="Não sabemos se as pesagens foram registradas. Verificando…" /> : null}
      <Button title="Registrar pesagens" disabled={weighings.length === 0 || !online || !price || !canEdit || add.busy} onPress={() => setConfirm(true)} />
      <ConfirmDialog
        visible={confirm}
        title="Registrar pesagens?"
        lines={weighings.map((g, i) => ({ label: `Pesagem ${i + 1}: ${gramsToKgLabel(g)}`, value: price ? formatBRL(previewKiloAmountCents(g, price)) : '—' }))}
        confirmLabel="Registrar pesagens"
        {...add.dialog}
        onCancel={() => setConfirm(false)}
        onConfirm={async () => {
          const outcome = await add.run({ weighings: weighings.map((weightGrams) => ({ weightGrams })), version: o.version });
          if (outcome.kind === 'conflict') setConflict(outcome.current as Order);
          setConfirm(false);
        }}
      />
      <ConflictSheet visible={conflict !== null} summary={conflict ? summarizeOrder(conflict) : []} onClose={() => setConflict(null)} onRedo={() => setConflict(null)} />
    </Screen>
  );
}

const operationNames: Record<string, string> = {
  OrderCreated: 'Pedido criado',
  OrderDetailsUpdated: 'Dados alterados',
  OrderItemAdded: 'Item incluído',
  OrderItemChanged: 'Item alterado',
  OrderItemRemoved: 'Item removido',
  WeighingAdded: 'Pesagem incluída',
  WeighingRemoved: 'Pesagem removida',
  OrderStatusChanged: 'Status de produção',
  OrderCanceled: 'Pedido cancelado',
  PaymentRegistered: 'Pagamento',
  PaymentReversed: 'Estorno',
  // Pedido do site e atendimento (06 §6.9 histórico, ADR-0046 item 24).
  WebOrderSubmitted: 'Enviado pelo site',
  WebOrderWithdrawn: 'Cliente desistiu',
  OrderAccepted: 'Pedido aceito',
  OrderRejected: 'Pedido recusado',
  WebOrderExpired: 'Expirou sem aceite',
  WebOrderAutoRejected: 'Recusado no fechamento',
  OrderFulfillmentChanged: 'Atendimento',
};

function describeChange(after: Record<string, unknown> | null): string | null {
  if (!after) return null;
  return Object.entries(after)
    .filter(([k]) => !k.endsWith('Id'))
    .map(([k, v]) => `${k}: ${typeof v === 'object' ? JSON.stringify(v) : String(v)}`)
    .join(' · ');
}

export function HistoryScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const timeZone = useSession((s) => s.me?.tenant.timeZone ?? 'America/Sao_Paulo');
  const history = useOrderHistory(id);
  const items = history.data?.pages.flatMap((p) => p.items) ?? [];
  return (
    <Screen>
      <Stack.Screen options={{ title: 'Histórico do pedido' }} />
      {history.isLoading ? <Skeleton /> : null}
      {history.isError ? <ErrorState message={errorMessage(history.error)} onRetry={() => void history.refetch()} /> : null}
      {items.map((h, i) => (
        <Card key={`${h.occurredAt}-${i}`}>
          <Row style={{ justifyContent: 'space-between' }}>
            <Text style={{ fontWeight: '700' }}>{operationNames[h.operationType] ?? h.operationType}</Text>
            <Text variant="small" muted>
              {formatDateTime(h.occurredAt, timeZone)}
            </Text>
          </Row>
          <Text variant="small" muted>
            {h.actor?.displayName ?? (h.origin === 'WEB' ? 'Cliente, pelo site' : 'Sistema')}
          </Text>
          {describeChange(h.after) ? <Text variant="small">{describeChange(h.after)}</Text> : null}
        </Card>
      ))}
      {history.hasNextPage ? <Button title="Carregar mais" variant="secondary" onPress={() => void history.fetchNextPage()} loading={history.isFetchingNextPage} /> : null}
    </Screen>
  );
}

/** RF-008: mudanças não vistas por quem chama; "Ciente" vale só para essa pessoa (RN-008.7). */
export function AlertsScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const timeZone = useSession((s) => s.me?.tenant.timeZone ?? 'America/Sao_Paulo');
  const alerts = useOrderAlerts(id);
  const ack = useAcknowledgeAlerts(id);
  return (
    <Screen>
      <Stack.Screen options={{ title: 'Mudanças no pedido' }} />
      {alerts.isLoading ? <Skeleton /> : null}
      {alerts.data?.length === 0 ? <EmptyState icon="checkmark-done-outline" title="Nada novo" /> : null}
      {alerts.data?.map((a) => (
        <Card key={a.eventId}>
          <Text style={{ fontWeight: '700' }}>{a.summary}</Text>
          <Text variant="small" muted>
            {a.actor?.displayName ?? 'Sistema'} · {formatDateTime(a.occurredAt, timeZone)}
            {a.affectsProduction ? ' · afeta a cozinha' : ''}
          </Text>
        </Card>
      ))}
      {ack.error ? <Banner tone="danger" text={errorMessage(ack.error)} /> : null}
      {alerts.data?.length ? (
        <Button title="Ciente" icon="checkmark" loading={ack.isPending} onPress={() => ack.mutate(alerts.data!.map((a) => a.eventId), { onSuccess: () => router.back() })} />
      ) : null}
    </Screen>
  );
}

/**
 * `PATCH /orders/{id}`: dados do pedido, não itens. Pago: só observação, mesa e comanda. Na entrega e na retirada,
 * também a forma prevista e o "troco para" até a quitação (ADR-0059 complementado em 2026-11-23, I1).
 */
export function EditOrderScreen() {
  const order = useLoadedOrder();
  const [reload, setReload] = useState(0);
  if (!order.data) return <Loading query={order} />;
  return <EditOrder key={reload} order={order.data} onRedo={() => setReload((r) => r + 1)} />;
}

function EditOrder({ order, onRedo }: { order: Order; onRedo: () => void }) {
  // O pedido como estava ao abrir: outro aparelho pode mudá-lo no meio da edição, e aí o `If-Match` desta versão dá `409`
  // em vez de gravar por cima (ADR-0034). "Refazer" abre o formulário de novo com o pedido atual.
  const [o] = useState(order);
  const isPaid = order.isPaid;
  const canEditFee = usePermission('orders.delivery-fee.edit');
  const [name, setName] = useState(o.customer?.name ?? '');
  const [phone, setPhone] = useState(formatPhone(o.customer?.phoneNumber));
  const [fulfillment, setFulfillment] = useState(o.fulfillmentType);
  const [fee, setFee] = useState(o.deliveryFee);
  const [table, setTable] = useState(o.tableLabel ?? '');
  const [tab, setTab] = useState(o.tabNumber ?? '');
  const [notes, setNotes] = useState(o.notes ?? '');
  const [street, setStreet] = useState(o.deliveryAddress?.street ?? '');
  const [number, setNumber] = useState(o.deliveryAddress?.number ?? '');
  const [neighborhood, setNeighborhood] = useState(o.deliveryAddress?.neighborhood ?? '');
  const [payment, setPayment] = useState<ExpectedPayment>({ expectedPaymentMethod: o.expectedPaymentMethod, changeFor: o.changeFor });
  const [tried, setTried] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [conflict, setConflict] = useState<Order | null>(null);
  const update = useUpdateOrder(o.id);
  const settings = useSettings();
  // Marmita e o delivery por telefone à la carte (entrega/retirada) editam cliente, atendimento e endereço; a comanda
  // do salão, mesa e comanda (06 §6.9 `PATCH /orders/{id}`).
  const phoneOrder = o.orderType === 'MARMITA' || (o.orderType === 'A_LA_CARTE' && o.fulfillmentType !== 'DINE_IN');
  const feeChanged = toCents(fee) !== toCents(o.deliveryFee);
  // Trocar o atendimento exige o módulo do novo atendimento (06 §6.9, ADR-0054 item 14): marmita → `MARMITA`; à la
  // carte em entrega/retirada → `DELIVERY`. Sem ele, a troca nem é oferecida (o servidor daria `403 ModuleNotEnabled`).
  const canSwitchFulfillment = useSession((s) => hasModule(s.me, o.orderType === 'MARMITA' ? 'MARMITA' : 'DELIVERY'));

  // Q-315: a taxa depois da criação só muda com `orders.delivery-fee.edit` (sem ela o campo nem vai; o servidor
  // responderia `403 PermissionDenied`). Só vai quando muda.
  const sentFee: string | undefined = !canEditFee || isPaid || !phoneOrder ? undefined : fulfillment === 'DELIVERY' ? (feeChanged ? fee : undefined) : o.fulfillmentType === 'DELIVERY' ? '0.00' : undefined;

  // Forma prevista e troco (I1): só na entrega/retirada não quitada; só vai o que mudou (`expectedPaymentPatch`).
  const paymentEditable = phoneOrder && !isPaid && fulfillment !== 'DINE_IN';
  const totalCents = editedTotalCents(o, fulfillment, sentFee, settings.data?.defaultDeliveryFee);
  const paymentBody = paymentEditable ? expectedPaymentPatch(o, payment, fulfillment) : {};
  const localIssues = paymentEditable ? expectedPaymentEditIssues(o, payment, fulfillment, totalCents, settings.data?.enabledPaymentMethods) : {};
  const shownIssues = tried ? localIssues : {};
  const typedPhone = phoneEdit(phone, o.customer?.phoneNumber);
  const phoneInvalid = phoneOrder && !isPaid && typedPhone.kind === 'invalid';

  const body = {
    ...(isPaid
      ? {}
      : phoneOrder
        ? {
            customerName: name.trim() || null,
            ...(typedPhone.kind === 'changed' ? { customerPhone: typedPhone.value } : {}),
            fulfillmentType: fulfillment,
            deliveryAddress: fulfillment === 'DELIVERY' ? { street, number: number || null, complement: o.deliveryAddress?.complement ?? null, neighborhood: neighborhood || null, reference: o.deliveryAddress?.reference ?? null } : null,
            ...(sentFee !== undefined ? { deliveryFee: sentFee } : {}),
            ...paymentBody,
          }
        : {}),
    tableLabel: table.trim() || null,
    tabNumber: tab.trim() || null,
    notes: notes.trim() || null,
  };

  return (
    <Screen>
      <Stack.Screen options={{ title: `Editar · #${o.orderNumber}` }} />
      {isPaid ? <Banner tone="info" text="Pedido quitado: só observação, mesa e comanda podem mudar." /> : null}
      {phoneOrder && !isPaid ? (
        <>
          <TextField label="Cliente" value={name} onChangeText={setName} />
          <TextField label="Telefone" value={phone} onChangeText={(t) => setPhone(maskBR(t))} keyboardType="phone-pad" error={(tried && phoneInvalid ? PHONE_ERROR : null) ?? fieldMessage(update.fieldErrors, 'customerPhone')} />
          {isDispatched(o.fulfillmentStatus) ? (
            // ADR-0046 item 19: trocar entrega ↔ retirada depois da saída → `409 OrderAlreadyDispatched`.
            <Banner tone="info" text={`${fulfillment === 'DELIVERY' ? 'Entrega' : 'Retirada'}: não muda depois que o pedido saiu.`} />
          ) : !canSwitchFulfillment ? (
            <Text muted testID="fulfillment-locked">
              {fulfillment === 'DELIVERY' ? 'Entrega' : 'Retirada'}: este estabelecimento não troca o atendimento deste pedido.
            </Text>
          ) : (
            <SegmentedControl
              value={fulfillment === 'DELIVERY' ? 'DELIVERY' : 'PICKUP'}
              onChange={(f) => setFulfillment(f)}
              options={[
                { value: 'PICKUP', label: 'Retirada' },
                { value: 'DELIVERY', label: 'Entrega' },
              ]}
            />
          )}
          {fulfillment === 'DELIVERY' ? (
            <>
              <TextField label="Rua" value={street} onChangeText={setStreet} />
              <Row>
                <View style={{ flex: 1 }}>
                  <TextField label="Número" value={number} onChangeText={setNumber} />
                </View>
                <View style={{ flex: 2 }}>
                  <TextField label="Bairro" value={neighborhood} onChangeText={setNeighborhood} />
                </View>
              </Row>
              {canEditFee ? (
                <MoneyInput label="Taxa de entrega" value={fee} onChange={setFee} />
              ) : (
                <Text muted testID="fee-locked">
                  Taxa de entrega: {formatBRL(o.deliveryFee)}. Depois de registrado, só gerente ou dono muda a taxa.
                </Text>
              )}
            </>
          ) : null}
          {paymentEditable ? (
            <ExpectedPaymentFields
              fulfillmentType={fulfillment === 'DELIVERY' ? 'DELIVERY' : 'PICKUP'}
              value={payment}
              onChange={setPayment}
              totalCents={totalCents}
              methods={settings.data?.enabledPaymentMethods}
              errors={{
                method: shownIssues.method ?? fieldMessage(update.fieldErrors, 'expectedPaymentMethod'),
                changeFor: shownIssues.changeFor ?? fieldMessage(update.fieldErrors, 'changeFor'),
              }}
            />
          ) : null}
        </>
      ) : null}
      {!phoneOrder ? (
        <Row>
          <View style={{ flex: 1 }}>
            <TextField label="Mesa" value={table} onChangeText={setTable} />
          </View>
          <View style={{ flex: 1 }}>
            <TextField label="Comanda" value={tab} onChangeText={setTab} />
          </View>
        </Row>
      ) : null}
      <TextField label="Observações" value={notes} onChangeText={setNotes} multiline />
      {update.error ? <Banner tone="danger" text={update.error} /> : null}
      <Button
        title="Salvar"
        onPress={() => {
          setTried(true);
          if (!phoneInvalid && !localIssues.method && !localIssues.changeFor) setConfirm(true);
        }}
      />
      <ConfirmDialog
        visible={confirm}
        title="Salvar alterações?"
        lines={[
          { label: 'Pedido', value: `#${o.orderNumber}` },
          ...(sentFee !== undefined ? [{ label: 'Taxa de entrega', value: `${formatBRL(o.deliveryFee)} → ${formatBRL(sentFee)}` }] : []),
          ...('expectedPaymentMethod' in paymentBody && paymentBody.expectedPaymentMethod !== o.expectedPaymentMethod
            ? [{ label: 'Forma prevista', value: expectedPaymentChangeText(o.expectedPaymentMethod, paymentBody.expectedPaymentMethod ?? null) }]
            : []),
          ...('changeFor' in paymentBody ? [{ label: 'Troco para', value: changeForChangeText(o.changeFor, paymentBody.changeFor ?? null) }] : []),
          // Saindo de dinheiro, o servidor apaga o "troco para" gravado (06 §6.9).
          ...(o.changeFor && paymentBody.expectedPaymentMethod !== undefined && paymentBody.expectedPaymentMethod !== 'CASH' ? [{ label: 'Troco para', value: changeForChangeText(o.changeFor, null) }] : []),
        ]}
        confirmLabel="Salvar alterações"
        {...update.dialog}
        onCancel={() => setConfirm(false)}
        onConfirm={async () => {
          const outcome = await update.run({ body, version: o.version });
          setConfirm(false);
          if (outcome.kind === 'confirmed') router.back();
          if (outcome.kind === 'conflict') setConflict(outcome.current as Order);
        }}
      />
      <ConflictSheet visible={conflict !== null} summary={conflict ? summarizeOrder(conflict) : []} onClose={onRedo} onRedo={onRedo} />
    </Screen>
  );
}
