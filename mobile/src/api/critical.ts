/**
 * Escritas [I] (06): descritas como dados para poderem ser gravadas em `pending_operations` e reenviadas
 * com a mesma chave e o mesmo corpo (08 §8.5). Única fonte desses caminhos.
 */
import { apiRequest, type ApiResult, type HttpMethod } from './client';
import type {
  CashMovementType,
  CreateOrderBody,
  EstimatedReadyMinutes,
  FulfillmentStatus,
  ImportStarterItemsBody,
  NewItemInput,
  ProductionStatus,
  RegisterPaymentBody,
  RejectionReasonCode,
  UpdateOrderBody,
  Uuid,
} from './types';

export interface CriticalRequest {
  method: HttpMethod;
  path: string;
  body?: unknown;
  /** Versão em cache no momento da confirmação (ADR-0034). */
  ifMatch?: number;
}

export const critical = {
  openBusinessDay: (body: { openingBalance: string; confirmSameDate: boolean }): CriticalRequest => ({
    method: 'POST',
    path: '/business-days',
    body,
  }),
  createOrder: (body: CreateOrderBody): CriticalRequest => ({ method: 'POST', path: '/orders', body }),
  addItems: (orderId: Uuid, items: NewItemInput[], version: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/items`,
    body: { items },
    ifMatch: version,
  }),
  addWeighings: (orderId: Uuid, weighings: { weightGrams: number }[], version: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/weighings`,
    body: { weighings },
    ifMatch: version,
  }),
  /** Aceite do pedido do site (ADR-0046 itens 6–9): [I][M]. */
  acceptOrder: (orderId: Uuid, estimatedReadyMinutes: EstimatedReadyMinutes | null, version: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/accept`,
    body: { estimatedReadyMinutes },
    ifMatch: version,
  }),
  registerPayment: (orderId: Uuid, body: RegisterPaymentBody, orderVersion: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/payments`,
    body,
    ifMatch: orderVersion,
  }),
  reversePayment: (paymentId: Uuid, reason: string, orderVersion: number): CriticalRequest => ({
    method: 'POST',
    path: `/payments/${paymentId}/reverse`,
    body: { reason },
    ifMatch: orderVersion,
  }),
  addCashMovement: (body: { movementType: CashMovementType; amount: string; description: string }): CriticalRequest => ({
    method: 'POST',
    path: '/closing/cash-movements',
    body,
  }),
  finalizeClosing: (body: { businessDayId: Uuid; countedCash: string; justification: string | null }, dayVersion: number): CriticalRequest => ({
    method: 'POST',
    path: '/closing/finalize',
    body,
    ifMatch: dayVersion,
  }),
  addAdjustment: (closingId: Uuid, body: { adjustmentType: string; amount: string; reason: string }): CriticalRequest => ({
    method: 'POST',
    path: `/closing/${closingId}/adjustments`,
    body,
  }),
  /** Itens prontos (ADR-0064): só acrescenta, sem `If-Match`. */
  importStarterItems: (body: ImportStarterItemsBody): CriticalRequest => ({ method: 'POST', path: '/starter-items/import', body }),
};

/** Escritas só [M] (If-Match, sem Idempotency-Key): passam por `useCriticalMutation` com `idempotent: false`. */
/** Confirmação da entrega do site (ADR-0067): o código do cliente ou, para gerente e proprietário, o motivo de concluir sem ele. */
export interface DeliveryProof {
  deliveryCode?: string;
  skipCodeReason?: string;
}

export const versioned = {
  updateOrder: (orderId: Uuid, body: UpdateOrderBody, version: number): CriticalRequest => ({
    method: 'PATCH',
    path: `/orders/${orderId}`,
    body,
    ifMatch: version,
  }),
  updateItem: (orderId: Uuid, itemId: Uuid, body: { quantity?: number; notes?: string | null }, version: number): CriticalRequest => ({
    method: 'PATCH',
    path: `/orders/${orderId}/items/${itemId}`,
    body,
    ifMatch: version,
  }),
  removeItem: (orderId: Uuid, itemId: Uuid, version: number): CriticalRequest => ({
    method: 'DELETE',
    path: `/orders/${orderId}/items/${itemId}`,
    ifMatch: version,
  }),
  removeWeighing: (orderId: Uuid, weighingId: Uuid, version: number): CriticalRequest => ({
    method: 'DELETE',
    path: `/orders/${orderId}/weighings/${weighingId}`,
    ifMatch: version,
  }),
  setStatus: (orderId: Uuid, productionStatus: ProductionStatus, version: number): CriticalRequest => ({
    method: 'PATCH',
    path: `/orders/${orderId}/status`,
    body: { productionStatus },
    ifMatch: version,
  }),
  cancelOrder: (orderId: Uuid, reason: string, version: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/cancel`,
    body: { reason },
    ifMatch: version,
  }),
  /** Recusa do pedido do site (ADR-0046 item 12): só [M]. */
  rejectOrder: (orderId: Uuid, reasonCode: Exclude<RejectionReasonCode, 'BUSINESS_DAY_CLOSED'>, message: string | null, version: number): CriticalRequest => ({
    method: 'POST',
    path: `/orders/${orderId}/reject`,
    body: { reasonCode, message },
    ifMatch: version,
  }),
  /** Atendimento de entrega/retirada (ADR-0046 item 18): só [M]. `completeProduction` exige também `production.update`. */
  setFulfillment: (orderId: Uuid, fulfillmentStatus: FulfillmentStatus, completeProduction: boolean, version: number, proof: DeliveryProof = {}): CriticalRequest => ({
    method: 'PATCH',
    path: `/orders/${orderId}/fulfillment`,
    body: { fulfillmentStatus, completeProduction, ...proof },
    ifMatch: version,
  }),
  /** Entregador (ADR-0067): `OUT_FOR_DELIVERY` → `DELIVERED`. */
  completeDelivery: (orderId: Uuid, version: number, deliveryCode?: string): CriticalRequest => ({
    method: 'POST',
    path: `/deliveries/${orderId}/complete`,
    body: deliveryCode ? { deliveryCode } : {},
    ifMatch: version,
  }),
};

/** `idempotencyKey` nulo: escrita só [M], protegida pelo If-Match (reenviar com a mesma versão dá 409, nunca duplica). */
export function sendCritical<T>(request: CriticalRequest, idempotencyKey: string | null): Promise<ApiResult<T>> {
  return apiRequest<T>(request.method, request.path, {
    body: request.body,
    ifMatch: request.ifMatch,
    idempotencyKey: idempotencyKey ?? undefined,
  });
}
