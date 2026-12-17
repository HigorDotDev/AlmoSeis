/** Personalização do estabelecimento (ADR-0063, 08 §8.10 `menu/branding`): telas, recorte e cabeçalho. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { configure, fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import type { ReactElement } from 'react';

import { configureApiClient } from '@/api/client';
import type { Me, Tenant } from '@/api/types';
import BrandingScreen from '@/features/branding/BrandingScreen';
import { centerCrop } from '@/features/branding/imageUpload';
import { AppHeader } from '@/features/shell/AppShell';
import { useConnectivity } from '@/stores/connectivity';
import { useSession } from '@/stores/session';

configure({ asyncUtilTimeout: 8000 });
jest.setTimeout(60_000);

jest.mock('expo-router', () => ({ router: { push: jest.fn(), back: jest.fn(), replace: jest.fn() }, Stack: { Screen: () => null } }));
jest.mock('expo-image-picker', () => ({ launchImageLibraryAsync: jest.fn(async () => ({ canceled: false, assets: [{ uri: 'file:///foto.jpg' }] })) }));
jest.mock('@/lib/confirm', () => ({ confirmAction: ({ onConfirm }: { onConfirm: () => void }) => onConfirm() }));
jest.mock('@/db/draftsRepo', () => ({ draftsRepo: {} }));
jest.mock('@/db/pendingOpsRepo', () => ({ pendingOpsRepo: {} }));
jest.mock('@/features/branding/imageUpload', () => ({
  ...jest.requireActual('@/features/branding/imageUpload'),
  uploadTenantImage: jest.fn(async (kind: string) => `t/t1/b/${kind.toLowerCase()}-nova.jpg`),
}));

const tenant: Tenant = {
  id: 't1',
  version: 3,
  name: 'Lanches do Beto',
  documentType: 'CNPJ',
  documentNumber: '11222333000181',
  city: 'Uberlândia',
  state: 'MG',
  timeZone: 'America/Sao_Paulo',
  behaviors: ['SNACK_BAR'],
  labels: ['BURGER_JOINT'],
  bannerUrl: null,
  profileImageUrl: null,
  logoUrl: null,
  createdAt: '2026-10-27T09:30:00Z',
};

const makeMe = (over: Partial<Me['tenant']> = {}, permissions: Me['permissions'] = ['orders.view', 'settings.manage']): Me => ({
  user: { id: 'u1', fullName: 'Beto', email: null, phoneNumber: null },
  tenant: { id: 't1', name: tenant.name, timeZone: tenant.timeZone, behaviors: ['SNACK_BAR'], labels: ['BURGER_JOINT'], modules: ['A_LA_CARTE', 'DELIVERY', 'FIXED_MENU'], ...over },
  employee: { id: 'e1', displayName: 'Beto', roles: ['OWNER'], hasPin: true },
  permissions,
  memberships: [],
  subscription: { status: 'TRIALING', trialEndsAt: null, daysLeft: 7, canWrite: true },
  sharedDevice: null,
  serverTime: '2026-12-17T12:00:00Z',
});

let current: Tenant;
let patches: { body: unknown; ifMatch: string | undefined }[];
const client = () => new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false, gcTime: 0 } } });
const renderWith = (ui: ReactElement) => render(<QueryClientProvider client={client()}>{ui}</QueryClientProvider>);

beforeEach(() => {
  current = tenant;
  patches = [];
  useConnectivity.setState({ online: true });
  useSession.setState({ status: 'signedIn', readOnly: false, me: makeMe() });
  configureApiClient({ getAccessToken: () => 'tok', refresh: async () => true, onSessionExpired: () => {}, onUpgradeRequired: () => {}, onSubscriptionInactive: () => {} });
  global.fetch = jest.fn(async (url: string, init: RequestInit = {}) => {
    const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
    if (!url.endsWith('/tenant')) return json(404, { errorCode: 'NotFound' });
    if (init.method === 'PATCH') {
      const body = JSON.parse(init.body as string);
      patches.push({ body, ifMatch: (init.headers as Record<string, string>)['If-Match'] });
      const url_ = (key: string | null | undefined, was: string | null) => (key === undefined ? was : key && `https://img.teste/${key}`);
      current = { ...current, version: current.version + 1, bannerUrl: url_(body.bannerImageKey, current.bannerUrl), profileImageUrl: url_(body.profileImageKey, current.profileImageUrl), logoUrl: url_(body.logoImageKey, current.logoUrl) };
    }
    return json(200, current);
  }) as unknown as typeof fetch;
});

describe('tela Personalização', () => {
  it('envia o banner e depois remove, cada um com a versão atual', async () => {
    await renderWith(<BrandingScreen />);
    expect(await screen.findByText('Sem banner')).toBeTruthy();

    await fireEvent.press(screen.getByTestId('pick-BANNER'));
    await waitFor(() => expect(patches).toEqual([{ body: { bannerImageKey: 't/t1/b/banner-nova.jpg' }, ifMatch: '"3"' }]));
    expect(await screen.findByLabelText('Banner atual')).toBeTruthy();

    await fireEvent.press(screen.getByTestId('remove-BANNER'));
    await waitFor(() => expect(patches[1]).toEqual({ body: { bannerImageKey: null }, ifMatch: '"4"' }));
    expect(await screen.findByText('Sem banner')).toBeTruthy();
  });

  it('sem página de pedidos não oferece banner; sem permissão não mostra botões', async () => {
    useSession.setState({ me: makeMe({ modules: ['PF', 'KILO'] }, ['orders.view']) });
    await renderWith(<BrandingScreen />);
    expect(await screen.findByText('Foto de perfil')).toBeTruthy();
    expect(screen.queryByText('Banner')).toBeNull();
    expect(screen.queryByText('Enviar')).toBeNull();
  });
});

describe('cabeçalho do app', () => {
  it('sem logo mostra o nome; com logo, a logo no lugar dele', async () => {
    const { unmount } = await renderWith(<AppHeader />);
    expect(screen.getByText('Lanches do Beto')).toBeTruthy();
    await unmount();

    useSession.setState({ me: makeMe({ logoUrl: 'https://img.teste/logo.png' }) });
    await renderWith(<AppHeader />);
    expect(screen.getByLabelText('Lanches do Beto')).toBeTruthy();
    expect(screen.queryByText('Lanches do Beto')).toBeNull();
  });
});

describe('recorte central', () => {
  it('corta as laterais ou em cima e embaixo, e não mexe no que já está na proporção', () => {
    expect(centerCrop(4000, 1000, 3)).toEqual({ originX: 500, originY: 0, width: 3000, height: 1000 });
    expect(centerCrop(3000, 4000, 3)).toEqual({ originX: 0, originY: 1500, width: 3000, height: 1000 });
    expect(centerCrop(1800, 600, 3)).toBeNull();
    expect(centerCrop(800, 600, 1)).toEqual({ originX: 100, originY: 0, width: 600, height: 600 });
  });
});
