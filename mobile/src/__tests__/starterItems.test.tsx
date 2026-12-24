/** Banco de itens prontos e fotos de sabor e adicional (ADR-0064; 06 §6.5 "Itens prontos", fetch simulado). */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { configure, fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import type { ReactElement } from 'react';

import { configureApiClient } from '@/api/client';
import type { Me, StarterItems, StarterSection } from '@/api/types';
import StarterItemsScreen from '@/features/starterItems/screens/StarterItemsScreen';
import { asksSiteSale, importBody, pickedSections, priceErrors, serverPriceErrors, visibleSections } from '@/features/starterItems/starterItems';
import { useConnectivity } from '@/stores/connectivity';
import { useSession } from '@/stores/session';
import { useStarterPrompt } from '@/stores/starterPrompt';
import Index from '../../app/index';
import { memory } from '@/test-utils/fakeDb';

configure({ asyncUtilTimeout: 8000 });
jest.setTimeout(60_000);

const mockRouter = { push: jest.fn(), back: jest.fn(), replace: jest.fn(), canGoBack: jest.fn(() => true) };
jest.mock('expo-router', () => ({
  get router() {
    return mockRouter;
  },
  Stack: { Screen: () => null },
  Redirect: ({ href }: { href: string }) => {
    const { Text } = jest.requireActual('react-native');
    return <Text>{`redirect ${href}`}</Text>;
  },
  useLocalSearchParams: () => ({}),
}));

jest.mock('@/db/pendingOpsRepo', () => ({ pendingOpsRepo: jest.requireActual('@/test-utils/fakeDb').pendingOpsRepo }));
jest.mock('@/db/draftsRepo', () => ({ draftsRepo: jest.requireActual('@/test-utils/fakeDb').draftsRepo }));
jest.mock('@/db/metaRepo', () => ({ metaRepo: jest.requireActual('@/test-utils/fakeDb').metaRepo }));

const section = (s: Partial<StarterSection> & Pick<StarterSection, 'code' | 'kind' | 'title' | 'items'>): StarterSection => ({
  target: 'FIXED_MENU',
  priceRule: s.kind === 'CATEGORY' ? 'NONE' : 'REQUIRED',
  priceScope: s.kind === 'BEVERAGE' ? 'SECTION' : 'ITEM',
  currentPrice: null,
  ...s,
});
const item = (code: string, name: string, extra = {}) => ({ code, name, imageUrl: null, isSuggested: true, isAdded: false, ...extra });

const bank = (): StarterItems => ({
  sections: [
    section({ code: 'CATEGORIES', kind: 'CATEGORY', title: 'Categorias', items: [item('CATEGORIES.LANCHES', 'Lanches'), item('CATEGORIES.ACAI', 'Açaí', { isSuggested: false })] }),
    section({ code: 'BURGER_ADDONS', kind: 'ADDON', title: 'Adicionais de lanche', items: [item('BURGER_ADDONS.BACON', 'Bacon'), item('BURGER_ADDONS.OVO', 'Ovo')] }),
    section({
      code: 'SODA_CAN_350',
      kind: 'BEVERAGE',
      title: 'Refrigerante lata 350 ml',
      currentPrice: '6.00',
      items: [item('SODA_CAN_350.COCA_COLA', 'Coca-Cola', { isAdded: true }), item('SODA_CAN_350.GUARANA', 'Guaraná')],
    }),
    section({ code: 'SODA_2L', kind: 'BEVERAGE', title: 'Refrigerante 2 L', items: [item('SODA_2L.COCA_COLA', 'Coca-Cola'), item('SODA_2L.GUARANA', 'Guaraná')] }),
  ],
});

describe('regras', () => {
  it('mostra só as sugestões, sem esconder o que já foi escolhido', () => {
    const codes = (all: boolean, selected: string[]) => visibleSections(bank().sections, all, new Set(selected))[0]!.items.map((i) => i.code);
    expect(codes(false, [])).toEqual(['CATEGORIES.LANCHES']);
    expect(codes(false, ['CATEGORIES.ACAI'])).toEqual(['CATEGORIES.LANCHES', 'CATEGORIES.ACAI']);
    expect(codes(true, [])).toHaveLength(2);
  });

  it('um preço por tamanho de bebida; o tamanho que já existe não pede preço; o já cadastrado não é enviado', () => {
    const picked = pickedSections(bank().sections, new Set(['SODA_CAN_350.COCA_COLA', 'SODA_CAN_350.GUARANA', 'SODA_2L.COCA_COLA', 'SODA_2L.GUARANA', 'BURGER_ADDONS.BACON']));
    expect(priceErrors(picked, {})).toEqual({ 'BURGER_ADDONS.BACON': 'Informe o preço.', SODA_2L: 'Informe o preço.' });
    expect(priceErrors(picked, { 'BURGER_ADDONS.BACON': '0.00', SODA_2L: '0.00' })).toEqual({ SODA_2L: 'Informe o preço.' });
    expect(asksSiteSale(picked)).toBe(true);
    expect(importBody(picked, { 'BURGER_ADDONS.BACON': '4.00', SODA_2L: '14.00' }, true)).toEqual({
      items: [
        { code: 'BURGER_ADDONS.BACON', price: '4.00' },
        { code: 'SODA_CAN_350.GUARANA', price: null },
        { code: 'SODA_2L.COCA_COLA', price: '14.00' },
        { code: 'SODA_2L.GUARANA', price: '14.00' },
      ],
      sellBeveragesOnSite: true,
    });
    expect(serverPriceErrors(picked, { 'items[2].price': ['Informe o preço.'], items: ['x'] })).toEqual({ SODA_2L: 'Informe o preço.' });
  });

  it('prato principal com preço zerado vai sem preço', () => {
    const dishes = [section({ code: 'MAIN_DISHES', target: 'PRODUCTS', kind: 'MAIN_DISH', priceRule: 'OPTIONAL', title: 'Pratos', items: [item('MAIN_DISHES.OMELETE', 'Omelete')] })];
    expect(priceErrors(dishes, {})).toEqual({});
    expect(importBody(dishes, { 'MAIN_DISHES.OMELETE': '0.00' }, false).items[0]!.price).toBeNull();
  });
});

describe('tela', () => {
  const calls: { method: string; path: string; body: unknown; key: string | null }[] = [];
  let unlinked: string[] = [];

  beforeEach(() => {
    calls.length = 0;
    memory.reset();
    unlinked = [];
    jest.clearAllMocks();
    useConnectivity.setState({ online: true });
    useStarterPrompt.setState({ pending: false });
    useSession.setState({
      status: 'signedIn',
      me: { tenant: { id: 't1', name: 'Loja', modules: ['FIXED_MENU'] }, employee: { id: 'e1' }, permissions: ['catalog.manage'], subscription: { canWrite: true } } as unknown as Me,
    });
    configureApiClient({ baseUrl: 'http://api.test/api/v1', getAccessToken: () => 'token', refresh: jest.fn(), onSessionLost: jest.fn() } as never);
    global.fetch = jest.fn(async (url: string, init: RequestInit = {}) => {
      const headers = new Headers(init.headers);
      const path = String(url).replace(/^.*\/api\/v1/, '');
      calls.push({ method: init.method ?? 'GET', path, body: init.body ? JSON.parse(String(init.body)) : null, key: headers.get('Idempotency-Key') });
      const data = path === '/starter-items/import' ? { created: 1, skipped: 0, unlinkedAddonGroups: unlinked } : bank();
      return new Response(JSON.stringify(data), { status: 200, headers: { 'Content-Type': 'application/json' } });
    }) as never;
  });

  const show = (ui: ReactElement) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity }, mutations: { gcTime: Infinity } } })}>{ui}</QueryClientProvider>);

  it('escolhe, exige o preço, envia com Idempotency-Key e volta', async () => {
    await show(<StarterItemsScreen />);
    expect((await screen.findByLabelText('Coca-Cola, Refrigerante lata 350 ml, já no cardápio')).props.accessibilityState).toEqual({ checked: true, disabled: true });
    expect(screen.queryByText('Pular por agora')).toBeNull();
    await fireEvent.press(screen.getByLabelText('Bacon, Adicionais de lanche'));
    await fireEvent.press(screen.getByLabelText('Continuar com 1 item'));

    await fireEvent.press(screen.getByLabelText('Adicionar 1 item'));
    expect(screen.getByText('Falta o preço de alguns itens.')).toBeTruthy();
    expect(calls.some((c) => c.method === 'POST')).toBe(false);

    await fireEvent.changeText(screen.getByLabelText('Bacon'), '400');
    await fireEvent.press(screen.getByLabelText('Adicionar 1 item'));
    await waitFor(() => expect(mockRouter.back).toHaveBeenCalledTimes(1));
    const post = calls.find((c) => c.method === 'POST')!;
    expect(post).toMatchObject({ path: '/starter-items/import', body: { items: [{ code: 'BURGER_ADDONS.BACON', price: '4.00' }], sellBeveragesOnSite: false } });
    expect(post.key).toBeTruthy();
  });

  it('categoria não tem preço: grava direto do primeiro passo', async () => {
    await show(<StarterItemsScreen />);
    await fireEvent.press(await screen.findByLabelText('Lanches, Categorias'));
    await fireEvent.press(screen.getByLabelText('Adicionar 1 item'));
    await waitFor(() => expect(mockRouter.back).toHaveBeenCalled());
  });

  it('avisa quando o grupo ficou sem categoria', async () => {
    unlinked = ['Adicionais de lanche'];
    await show(<StarterItemsScreen />);
    await fireEvent.press(await screen.findByLabelText('Lanches, Categorias'));
    await fireEvent.press(screen.getByLabelText('Adicionar 1 item'));
    expect(await screen.findByText(/em que pratos vale o grupo “Adicionais de lanche”/)).toBeTruthy();
    expect(mockRouter.back).not.toHaveBeenCalled();
  });

  it('depois de criar a conta dá para pular, e a marca é limpa', async () => {
    useStarterPrompt.setState({ pending: true });
    await show(<StarterItemsScreen />);
    await fireEvent.press(await screen.findByText('Pular por agora'));
    expect(mockRouter.replace).toHaveBeenCalledWith('/');
    expect(useStarterPrompt.getState().pending).toBe(false);
  });

  it('a entrada do app abre "Monte seu cardápio" só enquanto a marca do cadastro está ligada', async () => {
    useStarterPrompt.setState({ pending: true });
    const view = await render(<Index />);
    expect(screen.getByText('redirect /menu/starter-items')).toBeTruthy();
    await view.unmount();
    useStarterPrompt.setState({ pending: false });
    await render(<Index />);
    expect(screen.queryByText('redirect /menu/starter-items')).toBeNull();
  });
});
