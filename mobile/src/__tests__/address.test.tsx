/** Endereço pelo CEP (ADR-0066): preenche e trava, abre o que faltar e nunca prende quem está sem internet. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { useState } from 'react';

import { AddressFields, type AddressValue } from '@/features/address/AddressFields';
import { addressIssues, addressText, cleanAddress, emptyAddress, maskZipCode } from '@/features/address/address';

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const FLORES = { zipCode: '38400100', street: 'Rua das Flores', neighborhood: 'Centro', city: 'Uberlândia', state: 'MG' };
const replies: Record<string, () => Response> = {
  '38400100': () => json(200, FLORES),
  '38408200': () => json(200, { ...FLORES, zipCode: '38408200', street: 'Avenida Rondon Pacheco', neighborhood: 'Tibery' }),
  '38770000': () => json(200, { zipCode: '38770000', street: null, neighborhood: null, city: 'João Pinheiro', state: 'MG' }),
  '99999999': () => json(404, { status: 404, errorCode: 'ZipCodeNotFound', title: 'CEP não encontrado. Confira o número.' }),
  '11111111': () => json(503, { status: 503, errorCode: 'ZipCodeUnavailable', title: 'x' }),
};

let calls = 0;
beforeEach(() => {
  calls = 0;
  changes.mockClear();
  global.fetch = jest.fn(async (url: string) => {
    calls++;
    const reply = replies[url.split('/').at(-1)!];
    if (!reply) throw new TypeError('Network request failed');
    return reply();
  }) as unknown as typeof fetch;
});

let client: QueryClient;
afterEach(() => client.clear());

const changes = jest.fn();
function Host({ initial }: { initial: AddressValue }) {
  const [value, setValue] = useState(initial);
  return (
    <AddressFields
      value={value}
      onChange={(patch) => {
        changes(patch);
        setValue((v) => ({ ...v, ...patch }));
      }}
    />
  );
}
async function open(initial: AddressValue = emptyAddress()) {
  client = new QueryClient({ defaultOptions: { queries: { gcTime: 0 } } });
  await render(
    <QueryClientProvider client={client}>
      <Host initial={initial} />
    </QueryClientProvider>,
  );
}
const field = (label: string) => screen.getByLabelText(label).props as { value: string; editable: boolean };
const typeZip = (zip: string) => fireEvent.changeText(screen.getByLabelText('CEP'), zip);

describe('campos do endereço', () => {
  it('o CEP preenche e trava rua, bairro, cidade e UF; número e complemento ficam abertos', async () => {
    await open();
    for (const label of ['Rua', 'Número', 'Complemento (opcional)', 'Bairro', 'Cidade', 'UF']) expect(field(label).editable).toBe(false);
    await typeZip('38400100');
    await waitFor(() => expect(field('Rua').value).toBe('Rua das Flores'));
    expect(field('CEP').value).toBe('38400-100');
    expect([field('Bairro').value, field('Cidade').value, field('UF').value]).toEqual(['Centro', 'Uberlândia', 'MG']);
    for (const label of ['Rua', 'Bairro', 'Cidade', 'UF']) expect(field(label).editable).toBe(false);
    expect(field('Número').editable).toBe(true);
    expect(field('Complemento (opcional)').editable).toBe(true);
  });

  it('trocar o CEP troca o endereço e mantém o número', async () => {
    await open();
    await typeZip('38400100');
    await waitFor(() => expect(field('Rua').value).toBe('Rua das Flores'));
    await fireEvent.changeText(screen.getByLabelText('Número'), '45');
    await typeZip('38408-20');
    expect(field('Número').editable).toBe(false);
    await typeZip('38408-200');
    await waitFor(() => expect(field('Rua').value).toBe('Avenida Rondon Pacheco'));
    expect([field('Bairro').value, field('Número').value]).toEqual(['Tibery', '45']);
  });

  it('CEP único da cidade: rua e bairro abertos, cidade e UF travadas', async () => {
    await open();
    await typeZip('38770000');
    await waitFor(() => expect(field('Cidade').value).toBe('João Pinheiro'));
    await fireEvent.changeText(screen.getByLabelText('Rua'), 'Rua do Campo');
    expect([field('Rua').editable, field('Bairro').editable, field('Cidade').editable]).toEqual([true, true, false]);
    expect(field('Rua').value).toBe('Rua do Campo');
  });

  it('CEP que não existe: avisa e mantém o resto fechado', async () => {
    await open();
    await typeZip('99999999');
    expect(await screen.findByText('CEP não encontrado. Confira o número.')).toBeTruthy();
    expect(field('Rua').editable).toBe(false);
  });

  it.each(['11111111', '22222222'])('consulta fora do ar ou sem internet (%s): abre tudo para digitar', async (zip) => {
    await open();
    await typeZip(zip);
    expect(await screen.findByText('Não conseguimos consultar o CEP agora. Preencha o endereço.')).toBeTruthy();
    expect(field('Rua').editable).toBe(true);
    expect(calls).toBe(1);
  });

  it('abrir um endereço salvo não muda nada, mesmo com a rua diferente da do CEP', async () => {
    const saved = { ...FLORES, street: 'Rua das Flores (fundos)', number: '1', complement: null, reference: null };
    await open(saved);
    await waitFor(() => expect(field('Número').editable).toBe(true));
    expect(changes).not.toHaveBeenCalled();
  });
});

it('regras puras', () => {
  expect(maskZipCode('384001009')).toBe('38400-100');
  expect(addressIssues(null)).toEqual({ zipCode: 'Informe o CEP com 8 dígitos.' });
  expect(addressIssues({ ...emptyAddress(), zipCode: '38400-100' })).toEqual({ street: 'Informe a rua.' });
  const address = { ...emptyAddress(), zipCode: '38400-100', street: ' Rua A ', number: '1', state: 'mg' };
  expect(addressIssues(address)).toEqual({});
  expect(cleanAddress(address)).toMatchObject({ zipCode: '38400100', street: 'Rua A', state: 'MG', city: null });
  expect(addressText({ ...address, street: 'Rua A', reference: 'Portão' })).toBe('Rua A, 1 · CEP 38400-100 · Portão');
});
