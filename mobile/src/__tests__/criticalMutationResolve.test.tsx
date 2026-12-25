/**
 * Resposta perdida que o servidor confirma depois (08 §8.5 passo 4): a tela tem de seguir como numa confirmação normal.
 * Sem isso, a divisão da conta continuava na mesma pessoa e cobrava duas vezes.
 */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook } from '@testing-library/react-native';
import type { ReactNode } from 'react';

import { configureApiClient } from '@/api/client';
import { critical } from '@/api/critical';
import type { Me } from '@/api/types';
import { discardPending } from '@/features/sync/operations';
import { useCriticalMutation } from '@/features/sync/useCriticalMutation';
import { useConnectivity } from '@/stores/connectivity';
import { usePendingOps } from '@/stores/pendingOps';
import { useSession } from '@/stores/session';

import { memory } from '@/test-utils/fakeDb';

jest.mock('@/db/pendingOpsRepo', () => ({ pendingOpsRepo: jest.requireActual('@/test-utils/fakeDb').pendingOpsRepo }));
jest.mock('@/db/draftsRepo', () => ({ draftsRepo: jest.requireActual('@/test-utils/fakeDb').draftsRepo }));
jest.mock('@/db/metaRepo', () => ({ metaRepo: jest.requireActual('@/test-utils/fakeDb').metaRepo }));

const payment = () => critical.registerPayment('o1', { amount: '35.00', paymentMethod: 'PIX', cashReceived: null, label: null }, 4);
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

/** O que o servidor sabe da chave, e se ele responde aos envios. */
let known: 'COMPLETED' | 'NOT_FOUND';
let reachable: boolean;
let posts: string[];

beforeEach(() => {
  memory.reset();
  usePendingOps.getState().clear();
  posts = [];
  known = 'COMPLETED';
  reachable = false;
  useConnectivity.setState({ online: true });
  useSession.setState({ me: { tenant: { id: 't1' }, employee: { id: 'e1' } } as unknown as Me, status: 'signedIn' });
  configureApiClient({ getAccessToken: () => 'tok', refresh: async () => true, onSessionExpired: () => {}, onUpgradeRequired: () => {}, onSubscriptionInactive: () => {} });
  global.fetch = jest.fn(async (url: string, init?: RequestInit) => {
    if (String(url).includes('/operations/')) {
      const done = known === 'COMPLETED';
      return json(200, { key: 'k', status: known, responseStatus: done ? 201 : null, resourceId: done ? 'p1' : null, endpoint: null, createdAt: null, completedAt: null });
    }
    posts.push((init!.headers as Record<string, string>)['Idempotency-Key']!);
    if (!reachable) {
      reachable = true;
      throw new TypeError('Network request failed');
    }
    return json(201, { payment: { id: 'p1' }, order: { version: 5 } });
  }) as unknown as typeof fetch;
});

async function settle() {
  await act(async () => {
    for (let i = 0; i < 20; i++) await new Promise((r) => setTimeout(r, 0));
  });
}

async function setup() {
  const client = new QueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const onConfirmed = jest.fn();
  const view = await renderHook(() => useCriticalMutation<void, unknown>({ request: payment, describe: () => 'Pagamento', onConfirmed }), { wrapper });
  await act(async () => {
    expect((await view.result.current.run()).kind).toBe('unknown');
  });
  await settle();
  return { ...view, onConfirmed };
}

it('COMPLETED: entrega a resposta guardada ao `onConfirmed`, com a mesma chave, uma vez', async () => {
  const { result, onConfirmed } = await setup();
  expect(onConfirmed).toHaveBeenCalledTimes(1);
  expect(onConfirmed.mock.calls[0]![0]).toEqual({ payment: { id: 'p1' }, order: { version: 5 } });
  expect(posts).toHaveLength(2);
  expect(posts[1]).toBe(posts[0]);
  expect(result.current.state).toBe('idle');
  expect(memory.ops.size).toBe(0);
});

it('NOT_FOUND: dá para sair do diálogo, e tentar de novo não cria outra operação', async () => {
  known = 'NOT_FOUND';
  const { result, onConfirmed } = await setup();
  expect(result.current.state).toBe('failed');
  expect(result.current.dialog).toMatchObject({ loading: false, canLeave: true });
  await act(async () => {
    expect((await result.current.run()).kind).toBe('blocked');
  });
  expect(posts).toHaveLength(1);
  expect(onConfirmed).not.toHaveBeenCalled();
});

it('pendência descartada em outra tela: libera, e o próximo envio usa outra chave', async () => {
  known = 'NOT_FOUND';
  const { result, onConfirmed } = await setup();
  await act(async () => {
    await discardPending([...memory.ops.values()][0]!);
  });
  await settle();
  expect(result.current.state).toBe('idle');
  await act(async () => {
    expect((await result.current.run()).kind).toBe('confirmed');
  });
  expect(posts[1]).not.toBe(posts[0]);
  expect(onConfirmed).toHaveBeenCalledTimes(1);
});

it('pendência reenviada em outra tela: esta segue com o resultado', async () => {
  known = 'NOT_FOUND';
  const { result, onConfirmed } = await setup();
  known = 'COMPLETED';
  await act(async () => {
    await discardPending([...memory.ops.values()][0]!);
  });
  await settle();
  expect(onConfirmed).toHaveBeenCalledTimes(1);
  expect(result.current.state).toBe('idle');
});
