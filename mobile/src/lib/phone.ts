/** Telefones BR (08 §8.12). A API usa E.164 ("+5534999991234"). */
export function maskBR(input: string): string {
  const d = input.replace(/\D/g, '').replace(/^55(?=\d{10,11}$)/, '').slice(0, 11);
  if (d.length <= 2) return d.length ? `(${d}` : '';
  if (d.length <= 6) return `(${d.slice(0, 2)}) ${d.slice(2)}`;
  if (d.length <= 10) return `(${d.slice(0, 2)}) ${d.slice(2, 6)}-${d.slice(6)}`;
  return `(${d.slice(0, 2)}) ${d.slice(2, 7)}-${d.slice(7)}`;
}

/** "(34) 99999-1234" → "+5534999991234"; null quando não tem DDD + 8 ou 9 dígitos. */
export function toE164(input: string): string | null {
  const d = input.replace(/\D/g, '').replace(/^55(?=\d{10,11}$)/, '');
  return d.length === 10 || d.length === 11 ? `+55${d}` : null;
}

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

/** Máscara de CPF (11) ou CNPJ (14). */
export function maskDocument(input: string): string {
  const d = input.replace(/\D/g, '').slice(0, 14);
  if (d.length <= 11) {
    return d.replace(/(\d{3})(\d)/, '$1.$2').replace(/(\d{3})(\d)/, '$1.$2').replace(/(\d{3})(\d{1,2})$/, '$1-$2');
  }
  return d
    .replace(/^(\d{2})(\d)/, '$1.$2')
    .replace(/^(\d{2})\.(\d{3})(\d)/, '$1.$2.$3')
    .replace(/\.(\d{3})(\d)/, '.$1/$2')
    .replace(/(\d{4})(\d)/, '$1-$2');
}
