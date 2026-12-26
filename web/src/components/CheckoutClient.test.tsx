// @vitest-environment happy-dom
import { act, forwardRef, useEffect, useImperativeHandle, useRef, type ReactNode } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { ApiFailure } from '@/lib/api/client';
import type { DeliveryQuote, PlaceWebOrderRequest, PublicStore } from '@/lib/api/types';
import { DEFAULT_LIMITS, type CartLine } from '@/lib/cart';
import { loadCart, loadCustomer, loadOrders, saveCart, saveCustomer } from '@/lib/storage';

const { api, router } = vi.hoisted(() => {
  // A chave é lida quando o módulo carrega; a verificação só liga com `ANTI_BOT` no perfil.
  process.env.NEXT_PUBLIC_TURNSTILE_SITE_KEY = 'chave-de-teste';
  (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
  return {
    api: { getStore: vi.fn(), quoteDelivery: vi.fn(), placeOrder: vi.fn(), getZipCode: vi.fn() },
    router: { push: vi.fn(), replace: vi.fn() },
  };
});
vi.mock('next/navigation', () => ({ useRouter: () => router }));
vi.mock('next/link', () => ({ default: ({ href, children }: { href: string; children: ReactNode }) => <a href={href}>{children}</a> }));
vi.mock('@/lib/api/client', () => ({ browserApi: () => api }));
/** Um token novo por `reset()`, como o widget de verdade. */
vi.mock('./Turnstile', () => ({
  Turnstile: forwardRef<{ reset: () => void }, { onToken: (token: string | null) => void }>(function FakeTurnstile({ onToken }, ref) {
    const n = useRef(1);
    useEffect(() => onToken('token-1'), []);
    useImperativeHandle(ref, () => ({
      reset() {
        onToken(null);
        n.current += 1;
        const token = `token-${n.current}`;
        setTimeout(() => onToken(token), 0);
      },
    }));
    return null;
  }),
}));

import { CheckoutClient } from './CheckoutClient';

const store = {
  slug: 'ana',
  status: 'OPEN',
  name: 'Marmitaria da Ana',
  bannerUrl: null,
  profileImageUrl: null,
  sections: ['MARMITA'],
  address: null,
  contactPhone: null,
  hoursText: null,
  pickupAvailable: true,
  deliveryAvailable: true,
  deliveryRule: null,
  privacy: null,
  businessDate: '2026-12-25',
  menu: {
    marmitaSizes: [{ id: 'size-m', name: 'M', price: '20.00' }],
    mainDishes: [{ productId: 'frango', name: 'Frango grelhado', description: null, imageUrl: null, isAvailable: true }],
    sideDishes: [],
    addons: [],
    beverages: [{ productId: 'coca', name: 'Coca-Cola', description: null, imageUrl: null, price: '6.00', isAvailable: true }],
  },
  fixedMenu: null,
  limits: DEFAULT_LIMITS,
} as unknown as PublicStore;

const marmita: CartLine = { kind: 'MARMITA', id: 'l-marmita', sizeId: 'size-m', mainDishIds: ['frango'], sideDishIds: [], addons: [], quantity: 1, notes: '' };
const coca: CartLine = { kind: 'BEVERAGE', id: 'l-coca', productId: 'coca', quantity: 1 };

const quote = (id: string, fee: string): DeliveryQuote => ({
  quoteId: id,
  formattedAddress: 'Rua das Flores, 45 - Centro',
  distanceKm: '4.5',
  deliveryFee: fee,
  expiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
});
const ok = <T,>(data: T) => ({ ok: true, status: 200, data, headers: new Headers() });
const problem = (status: number, extra: Record<string, unknown>, retryAfterSeconds: number | null = null) =>
  ({ ok: false, kind: 'problem', status, problem: { status, ...extra }, retryAfterSeconds }) as { ok: false } & ApiFailure;
const placed = ok({ trackingToken: 'tok', trackingExpiresAt: '2099-01-01T00:00:00Z', totalAmount: '26.00' });

let root: Root;
let host: HTMLElement;

const page = () => host.textContent!.replace(/\s+/g, ' ');
const settle = () => act(async () => void (await new Promise((r) => setTimeout(r, 5))));
async function open(override: Partial<PublicStore> = {}) {
  const live = { ...store, ...override };
  api.getStore.mockResolvedValue(ok(live));
  await act(async () => root.render(<CheckoutClient initialStore={live} />));
  await settle();
}
const button = (label: string) => {
  const found = [...host.querySelectorAll('button')].find((b) => b.textContent!.replace(/\s+/g, ' ').trim().startsWith(label));
  if (!found) throw new Error(`Botão "${label}" não está na tela: ${page()}`);
  return found;
};
async function click(el: HTMLElement) {
  await act(async () => el.click());
  await settle();
}
const option = (label: string) => {
  const found = [...host.querySelectorAll('label.option')].find((l) => l.textContent!.includes(label));
  return found!.querySelector('input')!;
};
async function type(label: string, value: string) {
  const field = [...host.querySelectorAll('label.field')].find((l) => l.querySelector('.field-label')!.textContent!.trim().startsWith(label))!;
  const input = field.querySelector('input, textarea') as HTMLInputElement;
  await act(async () => {
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(input), 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
}
async function fillCustomer() {
  await type('Nome', 'Maria');
  await type('Telefone', '34988887777');
  await click(option('Pix'));
}
async function fillAddress() {
  await click(option('Entrega'));
  await type('CEP', '38400100');
  await settle();
  await type('Número', '45');
}
const input = (label: string) =>
  [...host.querySelectorAll('label.field')].find((l) => l.querySelector('.field-label')!.textContent!.trim().startsWith(label))!.querySelector('input')!;
const sent = (call = 0) => {
  const [, body, opts] = api.placeOrder.mock.calls[call]! as [string, PlaceWebOrderRequest, { idempotencyKey: string; turnstileToken: string | null }];
  return { body, ...opts };
};

beforeEach(() => {
  localStorage.clear();
  sessionStorage.clear();
  vi.resetAllMocks();
  api.getZipCode.mockImplementation(async (_slug: string, zip: string) =>
    zip === '99999999'
      ? problem(404, { errorCode: 'ZipCodeNotFound' })
      : zip === '38770000'
        ? ok({ zipCode: zip, street: null, neighborhood: null, city: 'João Pinheiro', state: 'MG' })
        : zip === '11111111'
          ? problem(503, { errorCode: 'ZipCodeUnavailable' })
          : ok({ zipCode: zip, street: zip === '38400200' ? 'Rua dos Cravos' : 'Rua das Flores', neighborhood: 'Centro', city: 'Uberlândia', state: 'MG' }),
  );
  saveCart('ana', { lines: [marmita, coca] });
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(async () => {
  await act(async () => root.unmount());
  host.remove();
});

describe('envio do pedido', () => {
  it('retirada: manda o pedido, guarda o acompanhamento e os dados, esvazia o carrinho', async () => {
    api.placeOrder.mockResolvedValue(placed);
    await open();
    await fillCustomer();
    await click(button('Enviar pedido'));

    expect(sent().body).toMatchObject({ customerName: 'Maria', fulfillmentType: 'PICKUP', deliveryAddress: null, expectedPaymentMethod: 'PIX', expectedTotal: '26.00' });
    expect(router.push).toHaveBeenCalledWith('/ana/pedido/tok?enviado=1');
    expect(loadCart('ana').lines).toEqual([]);
    expect(loadOrders('ana')).toMatchObject([{ trackingToken: 'tok', cart: { lines: [{ id: 'l-marmita' }, { id: 'l-coca' }] } }]);
    expect(loadCustomer('ana')).toMatchObject({ name: 'Maria', address: null, paymentMethod: 'PIX' });
  });

  it('sem "Lembrar meus dados", apaga os que estavam guardados', async () => {
    saveCustomer('ana', { name: 'Antiga', phone: '34988887777', address: null, paymentMethod: 'CASH' });
    api.placeOrder.mockResolvedValue(placed);
    await open();
    await click(option('Lembrar meus dados'));
    await click(button('Enviar pedido'));
    expect(sent().body.customerName).toBe('Antiga');
    expect(loadCustomer('ana')).toBeNull();
  });

  it('campos faltando: aponta e não envia', async () => {
    await open();
    await click(button('Enviar pedido'));
    expect(page()).toContain('Confira os campos destacados.');
    expect(page()).toContain('Informe seu nome');
    expect(page()).toContain('Escolha como vai pagar.');
    expect(api.placeOrder).not.toHaveBeenCalled();
  });

  it('rede caiu: o reenvio do mesmo pedido usa a mesma chave; pedido editado, chave nova', async () => {
    api.placeOrder.mockResolvedValue({ ok: false, kind: 'network', message: 'x' });
    await open();
    await fillCustomer();
    await click(button('Enviar pedido'));
    expect(page()).toContain('o pedido não será duplicado');
    await click(button('Enviar pedido'));
    await type('Observações', 'sem talher');
    await click(button('Enviar pedido'));
    expect(sent(1).idempotencyKey).toBe(sent(0).idempotencyKey);
    expect(sent(2).idempotencyKey).not.toBe(sent(0).idempotencyKey);
  });

  it('409 CartChanged: mostra o que mudou; aceitar tira o item que acabou e só então libera o envio', async () => {
    api.placeOrder.mockResolvedValue(
      problem(409, {
        errorCode: 'CartChanged',
        title: 'Seu pedido mudou.',
        cart: {
          items: [
            { index: 0, name: 'Marmita M', available: true, lineTotal: '20.00' },
            { index: 1, name: 'Coca-Cola', available: false, lineTotal: '0.00' },
          ],
          totalAmount: '20.00',
          unavailableProductIds: ['coca'],
        },
      }),
    );
    await open();
    await fillCustomer();
    await click(button('Enviar pedido'));
    expect(page()).toContain('Seu pedido mudou');
    expect(button('Enviar pedido').disabled).toBe(true);
    await click(button('Aceitar as mudanças'));
    expect(loadCart('ana').lines.map((l) => l.id)).toEqual(['l-marmita']);
    expect(page()).toContain('Pedido atualizado.');
    expect(button('Enviar pedido').disabled).toBe(false);
  });

  it('422 num item: o erro aparece na linha certa e some quando o pedido muda', async () => {
    api.placeOrder.mockResolvedValue(problem(422, { errorCode: 'ValidationFailed', errors: { 'items[1].quantity': ['Quantidade inválida.'] } }));
    await open();
    await fillCustomer();
    await click(button('Enviar pedido'));
    const line = [...host.querySelectorAll('ul.list > li')].find((li) => li.textContent!.includes('Quantidade inválida.'))!;
    expect(line.textContent).toContain('Coca-Cola');
    await click([...host.querySelectorAll('button')].find((b) => b.getAttribute('aria-label') === 'Aumentar Coca-Cola')!);
    expect(page()).not.toContain('Quantidade inválida.');
  });

  it('429: segura o botão até o prazo passar', async () => {
    api.placeOrder.mockResolvedValue(problem(429, {}, 30));
    await open();
    await fillCustomer();
    await click(button('Enviar pedido'));
    expect(page()).toContain('Você poderá tentar de novo em 30 s.');
    expect([...host.querySelectorAll('button')].find((b) => b.type === 'submit')!.disabled).toBe(true);
  });
});

describe('entrega', () => {
  it('cota, soma a taxa e manda a cotação; mudar a rua pede outra cotação', async () => {
    api.quoteDelivery.mockResolvedValue(ok(quote('q1', '3.60')));
    api.placeOrder.mockResolvedValue(placed);
    await open();
    await fillCustomer();
    await fillAddress();
    await click(button('Enviar pedido'));
    expect(page()).toContain('Calcule a taxa de entrega antes de enviar.');

    await click(button('Calcular taxa de entrega'));
    expect(page()).toContain('4,5 km · Entrega R$ 3,60');
    expect(page()).toContain('R$ 3,60 (4,5 km)');
    expect(page()).toContain('R$ 29,60');

    await type('CEP', '38400200');
    await settle();
    expect(page()).toContain('Você mudou o endereço. Calcule a entrega de novo.');
    await click(button('Enviar pedido'));
    expect(api.placeOrder).not.toHaveBeenCalled();

    await click(button('Calcular taxa de entrega'));
    await click(button('Enviar pedido'));
    expect(sent().body).toMatchObject({ fulfillmentType: 'DELIVERY', deliveryQuoteId: 'q1', expectedTotal: '29.60', deliveryAddress: { street: 'Rua dos Cravos' } });
    expect(loadCustomer('ana')?.address).toMatchObject({ street: 'Rua dos Cravos', number: '45' });
  });

  it('o CEP preenche e trava; sem ele, ou com um que não existe, o resto fica fechado', async () => {
    await open();
    await click(option('Entrega'));
    expect(input('Rua').readOnly).toBe(true);
    expect(input('Número').readOnly).toBe(true);
    await type('CEP', '38400100');
    await settle();
    expect([input('CEP').value, input('Rua').value, input('Bairro').value, input('Cidade').value, input('UF').value]).toEqual(['38400-100', 'Rua das Flores', 'Centro', 'Uberlândia', 'MG']);
    expect([input('Rua').readOnly, input('Bairro').readOnly, input('Cidade').readOnly]).toEqual([true, true, true]);
    expect([input('Número').readOnly, input('Complemento').readOnly]).toEqual([false, false]);

    await type('CEP', '99999999');
    await settle();
    expect(page()).toContain('CEP não encontrado. Confira o número.');
    expect([input('Rua').value, input('Rua').readOnly]).toEqual(['', true]);

    // CEP único da cidade: rua e bairro abertos.
    await type('CEP', '38770000');
    await settle();
    expect([input('Rua').readOnly, input('Bairro').readOnly, input('Cidade').readOnly]).toEqual([false, false, true]);

    // Consulta fora do ar: o cliente digita tudo.
    await type('CEP', '11111111');
    await settle();
    expect(page()).toContain('Não conseguimos consultar o CEP agora.');
    expect([input('Rua').readOnly, input('Cidade').readOnly]).toEqual([false, false]);
  });

  it('endereço lembrado no aparelho não muda ao abrir', async () => {
    const address = { street: 'Rua Antiga', number: '7', complement: null, neighborhood: 'Centro', city: 'Uberlândia', zipCode: '38400100', reference: null, state: 'MG' };
    saveCustomer('ana', { name: 'Maria', phone: '34988887777', address, paymentMethod: 'PIX' });
    await open();
    await click(option('Entrega'));
    expect([input('Rua').value, input('Número').value]).toEqual(['Rua Antiga', '7']);
  });

  it('fora da área: oferece retirar no local', async () => {
    api.quoteDelivery.mockResolvedValue(problem(422, { errorCode: 'OutOfDeliveryArea', distanceKm: '9.0', maxDistanceKm: '6.0' }));
    await open();
    await fillAddress();
    await click(button('Calcular taxa de entrega'));
    expect(page()).toContain('Fora da área de entrega.');
    await click(button('Retirar no local'));
    expect(option('Retirar no restaurante').checked).toBe(true);
    expect(page()).not.toContain('Fora da área de entrega.');
  });

  it('409 DeliveryQuoteChanged: confirmar reenvia com a cotação nova', async () => {
    api.quoteDelivery.mockResolvedValue(ok(quote('q1', '3.60')));
    api.placeOrder.mockResolvedValueOnce(problem(409, { errorCode: 'DeliveryQuoteChanged', quote: quote('q2', '5.00') })).mockResolvedValueOnce(placed);
    await open();
    await fillCustomer();
    await fillAddress();
    await click(button('Calcular taxa de entrega'));
    await click(button('Enviar pedido'));
    expect(page()).toContain('A taxa de entrega mudou');
    expect(page()).toContain('R$ 31,00');
    await click(button('Confirmar e enviar'));
    expect(sent(1).body).toMatchObject({ deliveryQuoteId: 'q2', expectedTotal: '31.00' });
    expect(sent(1).idempotencyKey).not.toBe(sent(0).idempotencyKey);
    expect(router.push).toHaveBeenCalled();
  });

  it('422 no endereço durante o envio: descarta a cotação', async () => {
    api.quoteDelivery.mockResolvedValue(ok(quote('q1', '3.60')));
    api.placeOrder.mockResolvedValue(problem(422, { errorCode: 'ValidationFailed', errors: { 'deliveryAddress.street': ['Rua não encontrada.'] } }));
    await open();
    await fillCustomer();
    await fillAddress();
    await click(button('Calcular taxa de entrega'));
    await click(button('Enviar pedido'));
    expect(page()).toContain('Rua não encontrada.');
    expect(page()).toContain('Calcule a entrega de novo.');
    expect(button('Calcular taxa de entrega').disabled).toBe(false);
  });

  it('o restaurante parou de entregar: volta para retirada', async () => {
    await open();
    await fillAddress();
    api.getStore.mockResolvedValue(ok({ ...store, deliveryAvailable: false }));
    await act(async () => void document.dispatchEvent(new Event('visibilitychange')));
    await settle();
    expect(option('Retirar no restaurante').checked).toBe(true);
  });
});

describe('verificação anti-robô', () => {
  it('um token por chamada: cotação, envio e reenvio usam tokens diferentes', async () => {
    api.quoteDelivery.mockResolvedValue(ok(quote('q1', '3.60')));
    api.placeOrder.mockResolvedValueOnce(problem(409, { errorCode: 'DeliveryQuoteChanged', quote: quote('q2', '5.00') })).mockResolvedValueOnce(placed);
    await open({ privacy: { controllerName: 'Ana', contact: null, thirdParties: ['ANTI_BOT'] } as unknown as PublicStore['privacy'] });
    await fillCustomer();
    await fillAddress();
    await click(button('Calcular taxa de entrega'));
    await click(button('Enviar pedido'));
    await click(button('Confirmar e enviar'));
    expect(api.quoteDelivery.mock.calls[0]![2]).toEqual({ turnstileToken: 'token-1' });
    expect(sent(0).turnstileToken).toBe('token-2');
    expect(sent(1).turnstileToken).toBe('token-3');
  });
});
