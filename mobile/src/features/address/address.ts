/** Endereço vindo do CEP (ADR-0066), sem React: máscara, limpeza para a API e texto. */
import type { Address } from '@/api/types';

export const emptyAddress = (): Address => ({ zipCode: null, street: '', number: null, complement: null, neighborhood: null, city: null, state: null, reference: null });

export const zipDigits = (zip: string | null | undefined): string => (zip ?? '').replace(/\D/g, '').slice(0, 8);

export function maskZipCode(input: string): string {
  const d = zipDigits(input);
  return d.length > 5 ? `${d.slice(0, 5)}-${d.slice(5)}` : d;
}

const nullIfBlank = (s: string | null | undefined) => (!s || s.trim() === '' ? null : s.trim());

/** Corpo da API: CEP só com dígitos, vazio → `null`. */
export function cleanAddress(a: Address): Address {
  return {
    street: a.street.trim(),
    number: nullIfBlank(a.number),
    complement: nullIfBlank(a.complement),
    neighborhood: nullIfBlank(a.neighborhood),
    reference: nullIfBlank(a.reference),
    zipCode: nullIfBlank(zipDigits(a.zipCode)),
    city: nullIfBlank(a.city),
    state: nullIfBlank(a.state)?.toUpperCase() ?? null,
  };
}

export interface AddressIssues {
  zipCode?: string;
  street?: string;
}

/** CEP e rua obrigatórios. Um problema por vez: sem o CEP, a rua ainda está fechada. */
export function addressIssues(a: Address | null | undefined): AddressIssues {
  if (zipDigits(a?.zipCode).length !== 8) return { zipCode: 'Informe o CEP com 8 dígitos.' };
  return a?.street.trim() ? {} : { street: 'Informe a rua.' };
}

/** Endereço numa linha: "Rua das Flores, 123, Centro · CEP 38400-100 · Portão verde". */
export function addressText(a: Address): string {
  const main = [a.street, a.number, a.complement, a.neighborhood].filter(Boolean).join(', ');
  return [main, a.zipCode ? `CEP ${maskZipCode(a.zipCode)}` : null, a.reference].filter(Boolean).join(' · ');
}
