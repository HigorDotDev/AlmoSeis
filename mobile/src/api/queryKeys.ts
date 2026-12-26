/** Chaves do TanStack Query e mapa entityType → invalidação (08 §8.3). */
import type { QueryClient, QueryKey } from '@tanstack/react-query';

import type { EntityType, MenuType, OrderFilters, ProductKind } from './types';

export const qk = {
  me: ['me'] as const,
  businessDay: ['businessDay', 'current'] as const,
  settings: ['settings'] as const,
  tenant: ['tenant'] as const,
  subscription: ['subscription'] as const,
  /** `GET /storefront` (página de pedidos, 06 §6.18). Fora do feed: sem invalidação por evento. */
  storefront: ['storefront'] as const,
  roles: ['roles'] as const,
  products: (f: { kind?: ProductKind; includeInactive?: boolean } = {}) => ['products', f] as const,
  product: (id: string) => ['products', 'detail', id] as const,
  marmitaSizes: (includeInactive = false) => ['marmitaSizes', includeInactive] as const,
  /** `GET /fixed-menu` inteiro (06 §6.5): qualquer raiz do cardápio fixo invalida tudo, porque a pausa muda os combos. */
  fixedMenu: (includeInactive = false) => ['fixedMenu', includeInactive] as const,
  /** `GET /starter-items` (banco de itens prontos, ADR-0064): sempre relido ao abrir a tela. */
  starterItems: ['starterItems'] as const,
  currentMenu: (menuType: MenuType) => ['menus', 'current', menuType] as const,
  menu: (id: string) => ['menus', id] as const,
  menuList: (f: object) => ['menus', 'list', f] as const,
  orders: (f: OrderFilters) => ['orders', 'list', f] as const,
  order: (id: string) => ['orders', id] as const,
  /**
   * Faixa "Novos do site" (`acceptanceStatus=AWAITING_ACCEPTANCE`): sob `['orders', 'list']`, invalidada junto. Com
   * filtro (aba Delivery: à la carte de entrega/retirada; aba Marmitas: marmita), uma entrada por filtro.
   */
  awaitingOrders: (f: OrderFilters = {}) => ['orders', 'list', 'awaiting', f] as const,
  /** Entregas do entregador (ADR-0067): sob `['orders', 'list']`, invalidadas pelos mesmos eventos. */
  deliveries: ['orders', 'list', 'deliveries'] as const,
  lastMarmitaOrder: (customerId: string | null) => ['orders', 'lastMarmita', customerId] as const,
  orderAlerts: (id: string) => ['orders', id, 'alerts'] as const,
  orderHistory: (id: string) => ['orders', id, 'history'] as const,
  orderPayments: (id: string) => ['orders', id, 'payments'] as const,
  production: (businessDayId: string | undefined) => ['production', businessDayId ?? 'current'] as const,
  /** `GET /zip-codes/{cep}` (ADR-0066): dado público, sem invalidação. */
  zipCode: (digits: string) => ['zipCode', digits] as const,
  customerSearch: (term: string) => ['customers', 'search', term] as const,
  customer: (id: string) => ['customers', id] as const,
  /**
   * `POST /customers/lookup` (EP-003 fatia 4, leitura com o telefone no corpo); sob `['customers']`, invalidada pelo
   * feed `CUSTOMER`/`ORDER`. O telefone fica só na chave do cache em memória (o cache não é persistido).
   */
  customerByPhone: (phoneE164: string) => ['customers', 'byPhone', phoneE164] as const,
  customerPending: (id: string) => ['customers', id, 'pending'] as const,
  closingSummary: (businessDayId?: string) => ['closing', 'summary', businessDayId ?? 'current'] as const,
  closingHistory: (f: object) => ['closing', 'history', f] as const,
  closing: (id: string) => ['closing', id] as const,
  closingMonthly: (month: string) => ['closing', 'monthly', month] as const,
  cashMovements: (businessDayId?: string) => ['closing', 'cashMovements', businessDayId ?? 'current'] as const,
  employees: (status?: string) => ['employees', status ?? 'all'] as const,
  employee: (id: string) => ['employees', 'detail', id] as const,
  invitations: ['employees', 'invitations'] as const,
  devices: ['devices'] as const,
  audit: (f: object) => ['audit', f] as const,
};

/** Prefixos a invalidar por entityType (08 §8.3). `entityId` refina o que for por id. */
export function keysForEntity(entityType: EntityType, entityId?: string | null, ownEmployeeId?: string | null): QueryKey[] {
  switch (entityType) {
    case 'TENANT':
      // Nome, comportamentos, rótulos e módulos (06 §6.12): o `me` remonta as abas e o menu (ADR-0055).
      return [['me'], ['tenant']];
    case 'ORDER':
      return [...(entityId ? [['orders', entityId]] : []), ['orders', 'list'], ['production'], ['customers']];
    case 'PAYMENT':
    case 'PAYMENT_REVERSAL':
      // O pedido do pagamento não vem no evento: invalida os detalhes de pedido em geral.
      return [['orders'], ['closing', 'summary']];
    case 'MENU':
      return [['menus']];
    case 'PRODUCT':
    case 'MARMITA_SIZE':
    case 'TENANT_SETTINGS':
      return [['products'], ['marmitaSizes'], ['settings']];
    case 'DISH_CATEGORY':
    case 'DISH':
    case 'BEVERAGE_TYPE':
    case 'COMBO':
    case 'ADDON_GROUP':
      // Cardápio fixo (06 §6.12): recarrega o `GET /fixed-menu` inteiro. Pausar um prato tira de venda os combos
      // que o usam sem entrada `COMBO` no feed.
      return [['fixedMenu']];
    case 'CUSTOMER':
      return [['customers']];
    case 'EMPLOYEE':
      return [...(entityId && entityId === ownEmployeeId ? [['me']] : []), ['employees']];
    case 'BUSINESS_DAY':
    case 'CASH_MOVEMENT':
    case 'DAILY_CLOSING':
    case 'CLOSING_ADJUSTMENT':
      return [['businessDay'], ['closing']];
    default:
      return [];
  }
}

export function invalidateEntity(
  client: QueryClient,
  entityType: EntityType,
  entityId?: string | null,
  ownEmployeeId?: string | null,
): void {
  for (const queryKey of keysForEntity(entityType, entityId, ownEmployeeId)) {
    void client.invalidateQueries({ queryKey });
  }
}

/**
 * O que vai para o cache guardado no aparelho. `me` fica de fora: quem o guarda é a sessão, e a cópia de até 5 minutos
 * atrás passava por cima da resposta nova ao abrir o app, com as permissões antigas de quem acabou de mudar de perfil.
 */
export function shouldPersistQuery(query: { queryKey: readonly unknown[]; state: { status: string } }): boolean {
  return query.state.status === 'success' && query.queryKey[0] !== qk.me[0];
}
