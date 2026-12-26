/** Aba "Entregas" do entregador e os perfis novos (ADR-0067). */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { Linking } from 'react-native';

import { configureApiClient } from '@/api/client';
import { qk, shouldPersistQuery } from '@/api/queryKeys';
import type { Delivery, Me, Permission } from '@/api/types';
import CourierTab, { collectText, mapsSearchUrl } from '@/features/delivery/screens/CourierTab';
import { visibleTabs } from '@/features/tenant/establishment';
import { useConnectivity } from '@/stores/connectivity';
import { useSession } from '@/stores/session';
import { useToast } from '@/stores/toast';

import { memory } from '@/test-utils/fakeDb';

jest.mock('expo-router', () => ({ router: { push: jest.fn() } }));
jest.mock('@/db/pendingOpsRepo', () => ({ pendingOpsRepo: jest.requireActual('@/test-utils/fakeDb').pendingOpsRepo }));
jest.mock('@/db/draftsRepo', () => ({ draftsRepo: jest.requireActual('@/test-utils/fakeDb').draftsRepo }));
jest.mock('@/db/metaRepo', () => ({ metaRepo: jest.requireActual('@/test-utils/fakeDb').metaRepo }));

const delivery: Delivery = {
  orderId: '0192d6a0-0000-7000-8000-000000000504',
  version: 3,
  orderNumber: 12,
  fulfillmentStatus: 'OUT_FOR_DELIVERY',
  outForDeliveryAt: '2026-12-26T22:00:00Z',
  customerName: 'Carla Souza',
  customerPhone: '+5534988887777',
  address: { zipCode: '38400100', street: 'Rua das Flores', number: '45', complement: 'Casa 2', neighborhood: 'Centro', city: 'Uberlândia', state: 'MG', reference: 'Portão verde' },
  notes: null,
  items: [{ quantity: 2, name: 'Hambúrguer' }],
  totalAmount: '55.00',
  amountDue: '55.00',
  expectedPaymentMethod: 'CASH',
  changeFor: '100.00',
};
const ready: Delivery = { ...delivery, orderId: '0192d6a0-0000-7000-8000-000000000505', orderNumber: 13, customerName: 'João', fulfillmentStatus: 'PENDING', amountDue: '0.00', changeFor: null };

const me = (permissions: Permission[]) =>
  ({ employee: { id: 'e1', displayName: 'Rui' }, tenant: { id: 't1', timeZone: 'America/Sao_Paulo', modules: ['A_LA_CARTE', 'DELIVERY', 'FIXED_MENU'] }, permissions }) as unknown as Me;

const writes: { method: string; path: string; headers: Record<string, string>; body: unknown }[] = [];
let list: Delivery[];
let onWrite: () => { status: number; body?: unknown };
let client: QueryClient;

beforeEach(() => {
  memory.reset();
  writes.length = 0;
  list = [delivery, ready];
  onWrite = () => ({ status: 204 });
  useToast.setState({ toasts: [] });
  useConnectivity.setState({ online: true });
  useSession.setState({ status: 'signedIn', me: me(['deliveries.complete']), readOnly: false });
  configureApiClient({ getAccessToken: () => 'tok', refresh: async () => true, onSessionExpired: () => {}, onUpgradeRequired: () => {}, onSubscriptionInactive: () => {} });
  global.fetch = jest.fn(async (url: string, init: RequestInit = {}) => {
    const path = url.replace(/^https?:\/\/[^/]+(\/api\/v1)?/, '');
    if ((init.method ?? 'GET') === 'GET') return new Response(JSON.stringify({ items: list }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    writes.push({ method: init.method!, path, headers: init.headers as Record<string, string>, body: JSON.parse(init.body as string) });
    const r = onWrite();
    return new Response(r.body === undefined ? null : JSON.stringify(r.body), { status: r.status, headers: { 'Content-Type': 'application/problem+json' } });
  }) as unknown as typeof fetch;
  client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
});
afterEach(() => client.clear());

const open = () =>
  render(
    <QueryClientProvider client={client}>
      <CourierTab />
    </QueryClientProvider>,
  );

describe('troca de perfil', () => {
  it('as permissões não vão para o cache guardado: ao abrir, vale a resposta do servidor', () => {
    expect(shouldPersistQuery({ queryKey: qk.me, state: { status: 'success' } })).toBe(false);
    expect(shouldPersistQuery({ queryKey: qk.deliveries, state: { status: 'success' } })).toBe(true);
    expect(shouldPersistQuery({ queryKey: qk.deliveries, state: { status: 'error' } })).toBe(false);
  });
});

describe('entregador', () => {
  it('só tem a aba Entregas; quem vê os pedidos não ganha a aba', () => {
    expect(visibleTabs(me(['deliveries.complete'])).map((t) => t.title)).toEqual(['Entregas']);
    expect(visibleTabs(me(['deliveries.complete', 'orders.view'])).map((t) => t.name)).not.toContain('entregas');
  });

  it('mostra endereço, o que cobrar e o troco; só o que saiu tem "Entregue"', async () => {
    await open();
    expect(await screen.findByText('#12 · Carla Souza')).toBeTruthy();
    expect(screen.getAllByText('Rua das Flores, 45, Casa 2, Centro · CEP 38400-100 · Portão verde')).toHaveLength(2);
    expect(screen.getByText('Cobrar R$ 55,00 · Dinheiro')).toBeTruthy();
    expect(screen.getByText('Levar troco para R$ 100,00 → troco R$ 45,00')).toBeTruthy();
    expect(screen.getByText('Já está pago. Não cobre nada.')).toBeTruthy();
    expect(screen.getByTestId('deliver-12')).toBeTruthy();
    expect(screen.queryByTestId('deliver-13')).toBeNull();
  });

  it('confirma a entrega com a versão do pedido e a lista recarrega', async () => {
    await open();
    await fireEvent.press(await screen.findByTestId('deliver-12'));
    expect(screen.getByText('Leve o dinheiro ao caixa: é ele quem registra o pagamento.')).toBeTruthy();
    list = [ready];
    await act(async () => {
      await fireEvent.press(screen.getAllByText('Entregue').at(-1)!);
    });
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]).toMatchObject({ method: 'POST', path: `/deliveries/${delivery.orderId}/complete` });
    expect(writes[0]!.headers['If-Match']).toBe('"3"');
    await waitFor(() => expect(screen.queryByText('#12 · Carla Souza')).toBeNull());
  });

  it('pedido do site: pede os 6 números, mostra quantas tentativas faltam e não oferece concluir sem o código', async () => {
    list = [{ ...delivery, requiresCode: true }];
    onWrite = () => ({ status: 422, body: { status: 422, errorCode: 'DeliveryCodeInvalid', attemptsLeft: 4 } });
    await open();
    await fireEvent.press(await screen.findByTestId('deliver-12'));
    const confirm = () =>
      act(async () => {
        await fireEvent.press(screen.getByTestId('confirm-button'));
      });
    await confirm();
    expect(screen.getByText('Digite os 6 números que o cliente informar.')).toBeTruthy();
    expect(writes).toHaveLength(0);
    expect(screen.queryByText('Concluir sem o código')).toBeNull();

    await fireEvent.changeText(screen.getByTestId('delivery-code'), '12 34-567');
    await confirm();
    expect(writes[0]!.body).toEqual({ deliveryCode: '123456' });
    expect(await screen.findByText('Código incorreto. Restam 4 tentativas.')).toBeTruthy();
    expect(screen.getByTestId('delivery-code')).toBeTruthy(); // continua aberto para corrigir
  });

  it('abre o mapa pelo endereço, sem complemento nem referência', async () => {
    const openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    list = [delivery];
    await open();
    await fireEvent.press(await screen.findByText('Ver no mapa'));
    expect(openURL).toHaveBeenCalledWith(mapsSearchUrl(delivery.address));
    expect(decodeURIComponent(mapsSearchUrl(delivery.address))).toContain('query=Rua das Flores, 45, Centro, Uberlândia, MG, 38400100');
    expect(collectText({ amountDue: '10.00', expectedPaymentMethod: null })).toBe('Cobrar R$ 10,00');
  });
});
