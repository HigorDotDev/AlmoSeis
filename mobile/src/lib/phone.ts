/** Só DDD e número: sem o +55 e sem o 0 de longa distância ("034 99999-1234"), como na página de pedidos. */
function nationalDigits(input: string): string {
  const d = input.replace(/\D/g, '');
  return (d.length > 11 ? d.replace(/^55/, '') : d).replace(/^0/, '');
}

/** Telefones BR (08 §8.12). A API usa E.164 ("+5534999991234"). */
export function maskBR(input: string): string {
  const d = nationalDigits(input).slice(0, 11);
  if (d.length <= 2) return d.length ? `(${d}` : '';
  if (d.length <= 6) return `(${d.slice(0, 2)}) ${d.slice(2)}`;
  if (d.length <= 10) return `(${d.slice(0, 2)}) ${d.slice(2, 6)}-${d.slice(6)}`;
  return `(${d.slice(0, 2)}) ${d.slice(2, 7)}-${d.slice(7)}`;
}

/** "(34) 99999-1234" → "+5534999991234"; null quando não tem DDD + 8 ou 9 dígitos. */
export function toE164(input: string): string | null {
  const d = nationalDigits(input);
  return d.length === 10 || d.length === 11 ? `+55${d}` : null;
}

/** Telefone digitado num formulário de edição, comparado com o gravado. */
export type PhoneEdit = { kind: 'unchanged' } | { kind: 'invalid' } | { kind: 'changed'; value: string | null };

/** Só vai o que a pessoa mudou; incompleto é erro, nunca "apagar". Vazio apaga. */
export function phoneEdit(typed: string, saved: string | null | undefined): PhoneEdit {
  if (typed === formatPhone(saved)) return { kind: 'unchanged' };
  if (typed.trim() === '') return { kind: 'changed', value: null };
  const value = toE164(typed);
  return value === null ? { kind: 'invalid' } : { kind: 'changed', value };
}

export const PHONE_ERROR = 'Telefone com DDD.';

/** DDDs em uso (Anatel). A mesma lista do servidor (`BrazilianMobile`). */
const AREA_CODES = new Set(
  '11 12 13 14 15 16 17 18 19 21 22 24 27 28 31 32 33 34 35 37 38 41 42 43 44 45 46 47 48 49 51 53 54 55 61 62 63 64 65 66 67 68 69 71 73 74 75 77 79 81 82 83 84 85 86 87 88 89 91 92 93 94 95 96 97 98 99'.split(' '),
);

/** Celular de quem cria conta (ADR-0062 item 5): DDD que existe, 9 na frente e não "tudo igual". E.164 ou null. */
export function toMobileE164(input: string): string | null {
  const e164 = toE164(input);
  if (!e164 || e164.length !== 14) return null;
  const valid = AREA_CODES.has(e164.slice(3, 5)) && e164[5] === '9' && !/^(\d)\1+$/.test(e164.slice(6));
  return valid ? e164 : null;
}

export const MOBILE_ERROR = 'Informe um celular válido com DDD.';

/** "+5534999991234" → "(34) 99999-1234". */
export function formatPhone(e164: string | null | undefined): string {
  return e164 ? maskBR(e164.replace(/^\+55/, '')) : '';
}

/** Login aceita e-mail ou telefone: telefone vira E.164, e-mail vai como digitado. */
export function normalizeLogin(input: string): string {
  const trimmed = input.trim();
  if (trimmed.includes('@')) return trimmed.toLowerCase();
  return toE164(trimmed) ?? trimmed;
}

/** Só os caracteres do documento: números e, no CNPJ alfanumérico (2026), letras maiúsculas. */
export function cleanDocument(input: string): string {
  return input.toUpperCase().replace(/[^0-9A-Z]/g, '').slice(0, 14);
}

/** Módulo 11; o valor do caractere é o código ASCII menos 48 (a mesma conta do servidor, `BrazilianDocument`). */
function checkDigit(body: string, weights: number[]): number {
  const offset = weights.length - body.length;
  const rest = [...body].reduce((sum, c, i) => sum + (c.charCodeAt(0) - 48) * weights[offset + i]!, 0) % 11;
  return rest < 2 ? 0 : 11 - rest;
}

/** CPF ou CNPJ com os dígitos verificadores certos; "tudo igual" não vale. Recebe com ou sem máscara. */
export function isValidDocument(input: string): boolean {
  const d = cleanDocument(input);
  const format = d.length === 11 ? /^\d{11}$/ : /^[0-9A-Z]{12}\d{2}$/;
  if (!format.test(d) || /^(.)\1+$/.test(d)) return false;
  const weights = d.length === 11 ? [11, 10, 9, 8, 7, 6, 5, 4, 3, 2] : [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
  const n = d.length - 2;
  return checkDigit(d.slice(0, n), weights) === Number(d[n]) && checkDigit(d.slice(0, n + 1), weights) === Number(d[n + 1]);
}

/** Máscara de CPF (11) ou CNPJ (14, com ou sem letras). */
export function maskDocument(input: string): string {
  const d = cleanDocument(input);
  if (d.length <= 11 && /^\d*$/.test(d)) {
    return d.replace(/(\d{3})(\d)/, '$1.$2').replace(/(\d{3})(\d)/, '$1.$2').replace(/(\d{3})(\d{1,2})$/, '$1-$2');
  }
  return d
    .replace(/^(\w{2})(\w)/, '$1.$2')
    .replace(/^(\w{2})\.(\w{3})(\w)/, '$1.$2.$3')
    .replace(/\.(\w{3})(\w)/, '.$1/$2')
    .replace(/\/(\w{4})(\w)/, '/$1-$2');
}
