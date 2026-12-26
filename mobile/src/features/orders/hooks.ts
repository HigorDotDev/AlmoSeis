/** Pedidos, produção e alertas (06 §6.9). */
import { useInfiniteQuery, useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';

import { critical, versioned, type DeliveryProof } from '@/api/critical';
import type { ApiError } from '@/api/errors';
import { ordersApi } from '@/api/endpoints/orders';
import { qk } from '@/api/queryKeys';
import type {
  CreateOrderBody,
  EstimatedReadyMinutes,
  FulfillmentStatus,
  NewItemInput,
  Order,
  OrderBalance,
  OrderFilters,
  ProductionStatus,
  UpdateOrderBody,
} from '@/api/types';
import { useCriticalMutation } from '@/features/sync/useCriticalMutation';
import { formatBRL } from '@/lib/money';
import { acceptanceStatusNames, fulfillmentStatusNames, orderTypeNames, productionNames, rejectionReasonNames } from '@/lib/strings';
import { gramsToKgLabel } from '@/lib/weight';

import { orderNumberLabel, type RejectReason } from './webOrders';

const STALE = 30_000;

export function useOrders(filters: OrderFilters, enabled = true) {
  return useInfiniteQuery({
    queryKey: qk.orders(filters),
    queryFn: async ({ pageParam }) => (await ordersApi.list({ ...filters, limit: filters.limit ?? 50, cursor: pageParam })).data,
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    staleTime: STALE,
    enabled,
  });
}

export function useOrder(id: string | undefined) {
  return useQuery({ queryKey: qk.order(id ?? ''), queryFn: async () => (await ordersApi.get(id!)).data, enabled: !!id, staleTime: STALE });
}

/** Último pedido de marmita do cliente, em qualquer dia, para "Repetir último pedido" (08 §8.9). */
export function useLastMarmitaOrder(customerId: string | null) {
  return useQuery({
    queryKey: qk.lastMarmitaOrder(customerId),
    queryFn: async () => {
      const page = (await ordersApi.list({ customerId: customerId!, allDays: true, orderType: 'MARMITA', cancellationStatus: 'ACTIVE', limit: 1 })).data;
      const last = page.items[0];
      return last ? (await ordersApi.get(last.id)).data : null;
    },
    enabled: !!customerId,
    staleTime: STALE,
  });
}

export function useOrderAlerts(id: string, enabled = true) {
  return useQuery({ queryKey: qk.orderAlerts(id), queryFn: async () => (await ordersApi.alerts(id)).data.items, enabled, staleTime: STALE });
}

export function useOrderHistory(id: string) {
  return useInfiniteQuery({
    queryKey: qk.orderHistory(id),
    queryFn: async ({ pageParam }) => (await ordersApi.history(id, pageParam)).data,
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    staleTime: STALE,
  });
}

/**
 * Faixa "Novos do site" (ADR-0046 item 21): `GET /orders?acceptanceStatus=AWAITING_ACCEPTANCE` do expediente aberto.
 * Fica sob `['orders', 'list']`: `OrderAwaitingAcceptance`/`OrderAccepted`/`OrderRejected` (entityType `ORDER`) e o
 * sync a invalidam. O intervalo é só uma rede de segurança para a expiração feita pelo job.
 */
export function useAwaitingOrders(enabled = true, filters: OrderFilters = {}) {
  return useQuery({
    queryKey: qk.awaitingOrders(filters),
    queryFn: async () => (await ordersApi.list({ ...filters, acceptanceStatus: 'AWAITING_ACCEPTANCE', limit: 50 })).data.items,
    enabled,
    staleTime: 15_000,
    refetchInterval: 30_000,
  });
}

export function useProduction(businessDayId: string | undefined, enabled = true) {
  return useQuery({
    queryKey: qk.production(businessDayId),
    queryFn: async () => (await ordersApi.production()).data,
    enabled,
    staleTime: 15_000,
    refetchInterval: 60_000,
  });
}

function invalidateOrderLists(client: QueryClient, orderId: string): void {
  void client.invalidateQueries({ queryKey: qk.order(orderId) });
  void client.invalidateQueries({ queryKey: ['orders', 'list'] });
  void client.invalidateQueries({ queryKey: ['production'] });
}

/** A escrita devolveu o pedido inteiro: ele vira o cache, e a próxima escrita já usa a versão nova. */
export function setOrderInCache(client: QueryClient, order: Order): void {
  client.setQueryData(qk.order(order.id), order);
  void client.invalidateQueries({ queryKey: ['orders', 'list'] });
  void client.invalidateQueries({ queryKey: ['production'] });
  void client.invalidateQueries({ queryKey: ['customers'] });
}

/** Pagamento/estorno devolvem só o saldo: aplica no cache e busca o pedido completo de novo. */
export function applyOrderBalance(client: QueryClient, balance: OrderBalance): void {
  client.setQueryData<Order>(qk.order(balance.id), (old) =>
    old
      ? { ...old, version: balance.version, totalAmount: balance.totalAmount, paidAmount: balance.paidAmount, balance: balance.balance, isPaid: balance.isPaid }
      : old,
  );
  void client.invalidateQueries({ queryKey: qk.order(balance.id) });
  void client.invalidateQueries({ queryKey: ['orders', 'list'] });
  void client.invalidateQueries({ queryKey: ['production'] });
  void client.invalidateQueries({ queryKey: ['customers'] });
  void client.invalidateQueries({ queryKey: ['closing'] });
}

export function describeOrder(body: CreateOrderBody, previewCents: number | null): string {
  const who = body.customerName ?? (body.tableLabel ? `Mesa ${body.tableLabel}` : body.tabNumber ? `Comanda ${body.tabNumber}` : null);
  const what =
    body.orderType !== 'A_LA_CARTE'
      ? `Pedido de ${orderTypeNames[body.orderType].toLowerCase()}`
      : body.fulfillmentType === 'DINE_IN'
        ? 'Comanda à la carte'
        : body.fulfillmentType === 'DELIVERY'
          ? 'Entrega à la carte'
          : 'Retirada à la carte';
  return [what, who, previewCents !== null ? formatBRL(previewCents) : null].filter(Boolean).join(' — ');
}

/**
 * `422 ProductUnavailable` (06 §6.1): algo acabou entre a leitura do cardápio e o envio. A mensagem é o `detail` do
 * servidor; o cardápio (fixo e do dia) e o catálogo recarregam para a tela já mostrar o item desabilitado.
 */
function refreshMenusOnUnavailable(client: QueryClient, error: ApiError): void {
  if (!error.is('ProductUnavailable')) return;
  void client.invalidateQueries({ queryKey: ['fixedMenu'] });
  void client.invalidateQueries({ queryKey: ['menus'] });
  void client.invalidateQueries({ queryKey: ['products'] });
}

export function useCreateOrder(options: { draftId: string | null; previewCents: number | null; onCreated: (order: Order) => void }) {
  const client = useQueryClient();
  return useCriticalMutation<CreateOrderBody, Order>({
    request: (body) => critical.createOrder(body),
    describe: (body) => describeOrder(body, options.previewCents),
    draftId: options.draftId,
    onConfirmed: (order) => {
      setOrderInCache(client, order);
      options.onCreated(order);
    },
    onRejected: (error) => {
      refreshMenusOnUnavailable(client, error);
      // A forma prevista saiu das habilitadas enquanto a tela estava aberta: recarrega as formas (06 §6.9).
      if (error.is('PaymentMethodDisabled')) void client.invalidateQueries({ queryKey: qk.settings });
    },
    successMessage: (order) => `Pedido #${order.orderNumber} registrado`,
  });
}

export function useAddItems(order: Order | undefined, draftId: string | null, onDone: () => void) {
  const client = useQueryClient();
  return useCriticalMutation<{ items: NewItemInput[]; version: number }, Order>({
    request: (v) => critical.addItems(order!.id, v.items, v.version),
    describe: (v) => `Incluir ${v.items.length} ${v.items.length === 1 ? 'item' : 'itens'} — pedido #${order?.orderNumber}`,
    draftId,
    onConfirmed: (o) => {
      setOrderInCache(client, o);
      onDone();
    },
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(order!.id), current as Order);
    },
    onRejected: (error) => {
      refreshMenusOnUnavailable(client, error);
    },
    successMessage: (o) => `Itens incluídos no pedido #${o.orderNumber}`,
  });
}

export function useAddWeighings(order: Order | undefined, onDone: () => void) {
  const client = useQueryClient();
  return useCriticalMutation<{ weighings: { weightGrams: number }[]; version: number }, Order>({
    request: (v) => critical.addWeighings(order!.id, v.weighings, v.version),
    describe: (v) => `Pesagem de ${v.weighings.map((w) => gramsToKgLabel(w.weightGrams)).join(', ')} — pedido #${order?.orderNumber}`,
    onConfirmed: (o) => {
      setOrderInCache(client, o);
      onDone();
    },
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(order!.id), current as Order);
    },
    successMessage: () => 'Pesagem registrada',
  });
}

/** Escritas só [M] no pedido: If-Match protege contra aplicar duas vezes. */
function useOrderVersioned<TVars>(
  orderId: string,
  build: (v: TVars) => ReturnType<typeof versioned.setStatus>,
  describe: (v: TVars) => string,
  success?: string,
  onRejected?: (error: ApiError) => void,
) {
  const client = useQueryClient();
  return useCriticalMutation<TVars, Order>({
    request: build,
    describe,
    idempotent: false,
    onConfirmed: (o) => setOrderInCache(client, o),
    onRejected: onRejected ? (error) => void onRejected(error) : undefined,
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(orderId), current as Order);
      void client.invalidateQueries({ queryKey: ['production'] });
    },
    successMessage: () => success ?? null,
  });
}

export function useSetProductionStatus(orderId: string) {
  return useOrderVersioned<{ status: ProductionStatus; version: number }>(
    orderId,
    (v) => versioned.setStatus(orderId, v.status, v.version),
    (v) => `Status: ${productionNames[v.status]}`,
  );
}

/**
 * `PATCH /orders/{id}` [M]. Desde 2026-11-23 também a forma prevista e o "troco para" (I1): `PaymentMethodDisabled`
 * recarrega as formas habilitadas; `OrderAlreadyPaid` (alguém quitou com a tela aberta) recarrega o pedido, e a tela
 * passa a mostrar só observação, mesa e comanda.
 */
export function useUpdateOrder(orderId: string) {
  const client = useQueryClient();
  return useOrderVersioned<{ body: UpdateOrderBody; version: number }>(
    orderId,
    (v) => versioned.updateOrder(orderId, v.body, v.version),
    () => 'Editar pedido',
    'Pedido atualizado',
    (error) => {
      if (error.is('PaymentMethodDisabled')) void client.invalidateQueries({ queryKey: qk.settings });
      if (error.is('OrderAlreadyPaid')) void client.invalidateQueries({ queryKey: qk.order(orderId) });
    },
  );
}

export function useUpdateItem(orderId: string) {
  return useOrderVersioned<{ itemId: string; body: { quantity?: number; notes?: string | null }; version: number }>(
    orderId,
    (v) => versioned.updateItem(orderId, v.itemId, v.body, v.version),
    () => 'Alterar item',
    'Item alterado',
  );
}

export function useRemoveItem(orderId: string) {
  return useOrderVersioned<{ itemId: string; version: number }>(orderId, (v) => versioned.removeItem(orderId, v.itemId, v.version), () => 'Remover item', 'Item removido');
}

export function useRemoveWeighing(orderId: string) {
  return useOrderVersioned<{ weighingId: string; version: number }>(
    orderId,
    (v) => versioned.removeWeighing(orderId, v.weighingId, v.version),
    () => 'Remover pesagem',
    'Pesagem removida',
  );
}

export function useCancelOrder(orderId: string) {
  return useOrderVersioned<{ reason: string; version: number }>(orderId, (v) => versioned.cancelOrder(orderId, v.reason, v.version), () => 'Cancelar pedido', 'Pedido cancelado');
}

/**
 * Aceite do pedido do site (ADR-0046 itens 6–9): [I][M]. `409 VersionConflict` traz o pedido atual em `current`
 * ("Já aceito por Bruno"); `WebOrderExpired` e `OrderNotAwaitingAcceptance` recarregam a faixa.
 */
export function useAcceptOrder(orderId: string, onAccepted?: (order: Order) => void) {
  const client = useQueryClient();
  return useCriticalMutation<{ estimatedReadyMinutes: EstimatedReadyMinutes | null; version: number }, Order>({
    request: (v) => critical.acceptOrder(orderId, v.estimatedReadyMinutes, v.version),
    describe: (v) => `Aceitar pedido do site${v.estimatedReadyMinutes ? ` — pronto em ~${v.estimatedReadyMinutes} min` : ''}`,
    onConfirmed: (o) => {
      setOrderInCache(client, o);
      onAccepted?.(o);
    },
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(orderId), current as Order);
      invalidateOrderLists(client, orderId);
    },
    onRejected: () => {
      invalidateOrderLists(client, orderId);
    },
    successMessage: (o) => `Pedido do site aceito: ${orderNumberLabel(o.orderNumber)}`,
  });
}

/** Recusa (ADR-0046 item 12): só [M]. */
export function useRejectOrder(orderId: string, onRejectedOk?: (order: Order) => void) {
  const client = useQueryClient();
  return useCriticalMutation<{ reasonCode: RejectReason; message: string | null; version: number }, Order>({
    request: (v) => versioned.rejectOrder(orderId, v.reasonCode, v.message, v.version),
    describe: (v) => `Recusar pedido do site — ${rejectionReasonNames[v.reasonCode]}`,
    idempotent: false,
    onConfirmed: (o) => {
      setOrderInCache(client, o);
      onRejectedOk?.(o);
    },
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(orderId), current as Order);
      invalidateOrderLists(client, orderId);
    },
    onRejected: () => {
      invalidateOrderLists(client, orderId);
    },
    successMessage: () => 'Pedido do site recusado',
  });
}

/**
 * Atendimento (ADR-0046 item 18): só [M]. Vale para pedidos do site e do app. `ProductionNotCompleted` (a cozinha
 * voltou o status enquanto a tela estava aberta) recarrega o pedido para o botão virar "Concluir e marcar".
 */
export function useSetFulfillment(orderId: string, orderNumber: number | null) {
  const client = useQueryClient();
  return useCriticalMutation<{ to: FulfillmentStatus; completeProduction: boolean; version: number; proof?: DeliveryProof }, Order>({
    request: (v) => versioned.setFulfillment(orderId, v.to, v.completeProduction, v.version, v.proof),
    describe: (v) => `${v.completeProduction ? 'Concluir e marcar ' : ''}${fulfillmentStatusNames[v.to]} — pedido ${orderNumberLabel(orderNumber)}`,
    idempotent: false,
    onConfirmed: (o) => setOrderInCache(client, o),
    onConflict: (current) => {
      if (current) client.setQueryData(qk.order(orderId), current as Order);
      invalidateOrderLists(client, orderId);
    },
    onRejected: () => {
      invalidateOrderLists(client, orderId);
    },
    successMessage: (o, v) => `${orderNumberLabel(o.orderNumber)}: ${fulfillmentStatusNames[v.to]}`,
  });
}

export function useAcknowledgeAlerts(orderId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (eventIds: string[]) => ordersApi.acknowledgeAlerts(orderId, eventIds),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['orders'] });
      void client.invalidateQueries({ queryKey: ['production'] });
    },
    // `404 NotFound` (06 §6.9): o pedido não existe mais para este estabelecimento. A mensagem é a genérica do `errorMessage`
    // ("Não encontrado."), e as listas recarregam para o card sumir.
    onError: (e: unknown) => {
      if ((e as Partial<ApiError>)?.status !== 404) return;
      void client.invalidateQueries({ queryKey: ['orders'] });
      void client.invalidateQueries({ queryKey: ['production'] });
    },
  });
}

/** Resumo legível do `current` de um 409 (ConflictSheet). */
export function summarizeOrder(order: Order): string[] {
  return [
    `Total: ${formatBRL(order.totalAmount)} (pago ${formatBRL(order.paidAmount)})`,
    `${order.items.length} ${order.items.length === 1 ? 'item' : 'itens'}: ${order.items.map((i) => `${i.quantity}× ${i.name}`).join(', ')}`,
    order.productionStatus ? `Produção: ${productionNames[order.productionStatus]}` : null,
    order.fulfillmentStatus ? `Atendimento: ${fulfillmentStatusNames[order.fulfillmentStatus]}` : null,
    order.acceptanceStatus !== 'ACCEPTED' ? `Pedido do site: ${acceptanceStatusNames[order.acceptanceStatus].toLowerCase()}` : null,
    order.isPaid ? 'Pedido quitado' : null,
  ].filter((l): l is string => l !== null);
}
