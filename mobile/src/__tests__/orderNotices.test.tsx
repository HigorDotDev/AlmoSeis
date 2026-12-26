/** ADR-0036 (complemento de 2026-12-26): faixa e som de pedido novo para a cozinha e de pedido pronto para todos. */
import { act, renderHook } from '@testing-library/react-native';
import { router } from 'expo-router';

import type { Me, RealtimeEnvelope } from '@/api/types';
import { useOrderNotices } from '@/features/orders/useOrderNotices';
import { emitRealtimeEvent } from '@/features/realtime/realtime';
import { usePreferences } from '@/stores/preferences';
import { useSession } from '@/stores/session';
import { useToast } from '@/stores/toast';

jest.mock('expo-router', () => ({ router: { push: jest.fn() } }));
const mockPlay = jest.fn();
jest.mock('@/features/production/orderSound', () => ({ useOrderSound: (kind: string) => ({ play: () => mockPlay(kind) }) }));
let mockWrote = false;
jest.mock('@/api/client', () => ({ ...jest.requireActual('@/api/client'), wroteRecently: () => mockWrote }));

const event = (eventType: string, data: Record<string, unknown>, actorEmployeeId = 'outro') =>
  act(async () => emitRealtimeEvent({ eventId: Math.random().toString(), eventType, seq: null, entityType: 'ORDER', entityId: 'o1', actorEmployeeId, data } as RealtimeEnvelope));
const texts = () => useToast.getState().toasts.map((t) => t.message);

async function as(permissions: string[]) {
  useSession.setState({ me: { employee: { id: 'eu' }, permissions } as unknown as Me });
  await renderHook(() => useOrderNotices());
}

beforeEach(() => {
  jest.useFakeTimers();
  mockPlay.mockClear();
  mockWrote = false;
  useToast.setState({ toasts: [] });
  usePreferences.setState({ orderSound: true });
});
afterEach(() => jest.useRealTimers());

it('cozinha: pedido do salão e mudança que afeta o preparo; quilo não', async () => {
  await as(['orders.view', 'production.view']);
  await event('OrderCreated', { orderNumber: 12, orderType: 'PF', label: 'Mesa 5' });
  await event('OrderCreated', { orderNumber: 13, orderType: 'KILO', label: 'Comanda 9' });
  await event('OrderAlertCreated', { orderNumber: 12, affectsProduction: true });
  await event('OrderAlertCreated', { orderNumber: 12, affectsProduction: false });
  expect(texts()).toEqual(['Novo pedido #12 · Mesa 5', 'O pedido #12 mudou']);
  expect(mockPlay.mock.calls).toEqual([['newOrder'], ['newOrder']]);
  useToast.getState().toasts[0]!.onPress!();
  expect(router.push).toHaveBeenCalledWith('/orders/o1');
});

it('atendente não recebe pedido novo, mas recebe o pronto; sem som, a faixa continua', async () => {
  usePreferences.setState({ orderSound: false });
  await as(['orders.view']);
  await event('OrderCreated', { orderNumber: 12, orderType: 'PF', label: 'Mesa 5' });
  await event('OrderStatusChanged', { orderNumber: 12, from: 'OPEN', to: 'IN_PROGRESS', label: 'Mesa 5' });
  await event('OrderStatusChanged', { orderNumber: 12, from: 'IN_PROGRESS', to: 'COMPLETED', label: null });
  expect(texts()).toEqual(['Pedido #12 pronto']);
  expect(mockPlay).not.toHaveBeenCalled();
});

it('cala só o aparelho que fez a ação, não o mesmo usuário em outro aparelho', async () => {
  await as(['orders.view', 'production.view']);
  mockWrote = true;
  await event('OrderCreated', { orderNumber: 1, orderType: 'PF' }, 'eu');
  expect(texts()).toEqual([]);
  await event('OrderCreated', { orderNumber: 2, orderType: 'PF' }, 'outro');
  mockWrote = false;
  await event('OrderCreated', { orderNumber: 3, orderType: 'PF' }, 'eu');
  expect(texts()).toEqual(['Novo pedido #2', 'Novo pedido #3']);
});
