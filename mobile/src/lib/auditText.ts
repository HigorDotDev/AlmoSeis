/**
 * Textos do histórico do pedido e do histórico de operações. As chaves são os `operationType` e os campos de
 * `before`/`after` que o servidor grava (07, `IAuditWriter`); o que não está aqui não aparece como código em inglês.
 */
import { formatBRL } from './money';
import {
  acceptanceStatusNames,
  fulfillmentNames,
  fulfillmentStatusNames,
  orderTypeNames,
  paymentMethodNames,
  productionNames,
  rejectionReasonNames,
} from './strings';
import { gramsToKgLabel } from './weight';

const operations: Record<string, string> = {
  OrderCreated: 'Pedido criado',
  OrderDetailsUpdated: 'Dados do pedido alterados',
  OrderItemAdded: 'Item incluído',
  OrderItemChanged: 'Item alterado',
  OrderItemRemoved: 'Item removido',
  WeighingAdded: 'Pesagem incluída',
  WeighingRemoved: 'Pesagem removida',
  ProductionStatusChanged: 'Status de produção',
  OrderCanceled: 'Pedido cancelado',
  OrderFulfillmentChanged: 'Atendimento',
  OrderAccepted: 'Pedido do site aceito',
  OrderRejected: 'Pedido do site recusado',
  WebOrderSubmitted: 'Pedido enviado pelo site',
  WebOrderWithdrawn: 'Cliente desistiu do pedido',
  WebOrderExpired: 'Pedido do site expirou sem aceite',
  WebOrderAutoRejected: 'Pedido do site recusado no fechamento',
  WebOrderAnonymized: 'Dados do cliente apagados do pedido',
  PaymentRegistered: 'Pagamento registrado',
  PaymentReversed: 'Pagamento estornado',
  BusinessDayOpened: 'Expediente aberto',
  ClosingFinalized: 'Expediente fechado',
  ClosingAdjustmentCreated: 'Ajuste de fechamento',
  CashMovementRegistered: 'Movimentação de caixa',
  ProductCreated: 'Produto criado',
  ProductUpdated: 'Produto alterado',
  MarmitaSizeCreated: 'Tamanho de marmita criado',
  MarmitaSizeUpdated: 'Tamanho de marmita alterado',
  FixedMenuItemCreated: 'Item do cardápio criado',
  FixedMenuItemUpdated: 'Item do cardápio alterado',
  FixedMenuAvailabilityChanged: 'Item do cardápio pausado ou reativado',
  MenuCreated: 'Cardápio criado',
  MenuItemsReplaced: 'Cardápio alterado',
  MenuItemUpdated: 'Item do cardápio do dia alterado',
  MenuCloned: 'Cardápio copiado',
  MenuMaterialized: 'Cardápio do dia montado',
  CustomerCreated: 'Cliente cadastrado',
  CustomerUpdated: 'Cliente alterado',
  CustomerAnonymized: 'Cliente anonimizado',
  EmployeeRolesChanged: 'Perfis do funcionário alterados',
  EmployeeDeactivated: 'Funcionário desativado',
  EmployeeReactivated: 'Funcionário reativado',
  EmployeePinChanged: 'PIN alterado',
  InvitationCreated: 'Convite criado',
  InvitationRevoked: 'Convite revogado',
  InvitationAccepted: 'Convite aceito',
  PasswordResetCodeIssued: 'Código de redefinição de senha gerado',
  PasswordReset: 'Senha redefinida',
  PasswordChanged: 'Senha alterada',
  SharedDeviceRegistered: 'Aparelho compartilhado registrado',
  SharedDeviceRevoked: 'Aparelho compartilhado removido',
  StorefrontUpdated: 'Página de pedidos alterada',
  SubscriptionStatusChanged: 'Situação da assinatura',
  TenantSignedUp: 'Estabelecimento cadastrado',
  TenantUpdated: 'Dados do estabelecimento alterados',
  TenantLabelsChanged: 'Nomes das abas alterados',
  TenantBrandingChanged: 'Imagens do estabelecimento alteradas',
  TenantSettingsUpdated: 'Configurações alteradas',
  TenantBehaviorAdded: 'Tipo de estabelecimento incluído',
  TenantModulesChanged: 'Módulos alterados',
};

export const operationLabel = (type: string): string => operations[type] ?? 'Outra operação';

const entities: Record<string, string> = {
  ORDER: 'Pedido',
  PAYMENT: 'Pagamento',
  BUSINESS_DAY: 'Expediente',
  DAILY_CLOSING: 'Fechamento',
  CLOSING_ADJUSTMENT: 'Ajuste',
  CASH_MOVEMENT: 'Caixa',
  PRODUCT: 'Produto',
  MARMITA_SIZE: 'Tamanho de marmita',
  MENU: 'Cardápio',
  DISH: 'Prato',
  DISH_CATEGORY: 'Categoria',
  BEVERAGE_TYPE: 'Bebida',
  BEVERAGE_FLAVOR: 'Sabor',
  COMBO: 'Combo',
  ADDON_GROUP: 'Grupo de adicionais',
  ADDON_OPTION: 'Adicional',
  CUSTOMER: 'Cliente',
  EMPLOYEE: 'Funcionário',
  INVITATION: 'Convite',
  USER: 'Conta',
  SHARED_DEVICE: 'Aparelho',
  STOREFRONT: 'Página de pedidos',
  SUBSCRIPTION: 'Assinatura',
  TENANT: 'Estabelecimento',
  TENANT_SETTINGS: 'Configurações',
};

export const entityLabel = (type: string): string => entities[type] ?? 'Outro';

type Values = Record<string, unknown>;

const named = (names: Record<string, string>) => (v: unknown) => names[String(v)] ?? null;
const money = (label: string) => (v: unknown) => `${label} ${formatBRL(String(v))}`;
const text = (label: string) => (v: unknown) => `${label} ${String(v)}`;

/** Campos mostrados, na ordem; `null`, vazio e ids ficam de fora. */
const fields: [string, (value: unknown) => string | null][] = [
  ['orderNumber', (v) => `#${String(v)}`],
  ['orderType', named(orderTypeNames)],
  ['fulfillmentType', named(fulfillmentNames)],
  ['weightGrams', (v) => gramsToKgLabel(Number(v))],
  ['amount', (v) => formatBRL(String(v))],
  ['paymentMethod', named(paymentMethodNames)],
  ['lineTotal', (v) => formatBRL(String(v))],
  ['productionStatus', named(productionNames)],
  ['fulfillmentStatus', named(fulfillmentStatusNames)],
  ['acceptanceStatus', named(acceptanceStatusNames)],
  ['reasonCode', named(rejectionReasonNames)],
  ['reason', text('Motivo:')],
  ['estimatedReadyMinutes', (v) => `pronto em ~${String(v)} min`],
  ['tableLabel', text('Mesa')],
  ['tabNumber', text('Comanda')],
  ['notes', text('Obs.:')],
  ['expectedPaymentMethod', (v) => (named(paymentMethodNames)(v) ? `paga com ${named(paymentMethodNames)(v)!.toLowerCase()}` : null)],
  ['changeFor', money('troco para')],
  ['deliveryFee', (v) => (Number(v) > 0 ? `taxa ${formatBRL(String(v))}` : null)],
  ['paidAmount', money('total pago')],
  ['orderTotal', money('total do pedido')],
  ['totalAmount', money('total')],
];

/** "2× X-Burguer · R$ 44,00 · total do pedido R$ 57,00". O que saiu (item, pesagem, valor estornado) está no `before`. */
export function changeText(before: Values | null | undefined, after: Values | null | undefined): string | null {
  const removed = Object.fromEntries(['name', 'quantity', 'weightGrams', 'amount', 'lineTotal'].map((k) => [k, before?.[k]]));
  const values: Values = { ...removed, ...after };
  const item = values.name ? `${values.quantity ? `${String(values.quantity)}× ` : ''}${String(values.name)}` : null;
  const parts = fields.map(([key, show]) => (values[key] === null || values[key] === undefined || values[key] === '' ? null : show(values[key])));
  return [item, ...parts].filter(Boolean).join(' · ') || null;
}
