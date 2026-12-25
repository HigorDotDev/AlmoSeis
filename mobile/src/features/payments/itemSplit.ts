/**
 * Divisão da conta por itens (ADR-0021): cada linha do pedido é repartida em unidades (2 hambúrgueres → 2) e cada
 * unidade em partes (1 refrigerante de 2 L em 3 → 1/3). Só contas; o valor oficial continua sendo o saldo da API.
 */
import type { Order } from '@/api/types';
import { itemWithChildrenCents } from '@/features/orders/aLaCarte';
import { toCents } from '@/lib/money';
import { gramsToKgLabel } from '@/lib/weight';

/** Uma linha que se paga: item (com adicionais e partes do combo), pesagem ou taxa de entrega. */
export interface SplitLine {
  id: string;
  name: string;
  detail: string | null;
  quantity: number;
  totalCents: number;
}

/** `parts` partes, cada uma valendo `1/of` de uma unidade: { parts: 1, of: 3 } = um terço. */
export interface Share {
  parts: number;
  of: number;
}

/** O que um pagamento cobriu, por linha. */
export type Shares = Record<string, Share>;

export interface LineSplit extends SplitLine {
  /** Em quantas partes cada unidade está dividida agora. */
  divisor: number;
  /** O divisor só anda em múltiplos deste: com 1/3 já pago, cabem 3, 6, 9… */
  minDivisor: number;
  totalParts: number;
  paidParts: number;
  selectedParts: number;
  selectedCents: number;
}

export const MAX_DIVISOR = 20;

export function splitLines(order: Order): SplitLine[] {
  const lines: SplitLine[] = order.items.map((i) => ({
    id: i.id,
    name: i.name,
    detail: [...i.addons.map((a) => a.name), ...(i.notes ? [i.notes] : [])].join(', ') || null,
    quantity: i.quantity,
    totalCents: itemWithChildrenCents(i),
  }));
  for (const w of order.weighings) lines.push({ id: w.id, name: `Pesagem ${gramsToKgLabel(w.weightGrams)}`, detail: null, quantity: 1, totalCents: toCents(w.amount) });
  lines.push({ id: 'delivery-fee', name: 'Taxa de entrega', detail: null, quantity: 1, totalCents: toCents(order.deliveryFee) });
  return lines.filter((l) => l.totalCents > 0);
}

const gcd = (a: number, b: number): number => (b === 0 ? a : gcd(b, a % b));

function reduce({ parts, of }: Share): Share {
  const d = gcd(parts, of) || 1;
  return { parts: parts / d, of: of / d };
}

/** Soma exata, em fração, do que os pagamentos já cobriram da linha. */
function paidShare(line: SplitLine, paid: Shares[]): Share {
  let sum: Share = { parts: 0, of: 1 };
  for (const shares of paid) {
    const s = shares[line.id];
    if (s) sum = reduce({ parts: sum.parts * s.of + s.parts * sum.of, of: sum.of * s.of });
  }
  // A quantidade pode ter diminuído depois do pagamento.
  return sum.parts > line.quantity * sum.of ? { parts: line.quantity, of: 1 } : sum;
}

export function lineSplit(line: SplitLine, paid: Shares[], chosenDivisor: number | undefined, wantedParts: number): LineSplit {
  const already = paidShare(line, paid);
  const divisor = chosenDivisor && chosenDivisor % already.of === 0 ? chosenDivisor : already.of;
  const totalParts = line.quantity * divisor;
  const paidParts = already.parts * (divisor / already.of);
  const selectedParts = Math.min(wantedParts, totalParts - paidParts);
  // Pelo acumulado, os centavos que sobram da divisão caem numa das partes, e a soma bate com a linha.
  const upTo = (parts: number) => Math.floor((line.totalCents * parts) / totalParts);
  return { ...line, divisor, minDivisor: already.of, totalParts, paidParts, selectedParts, selectedCents: upTo(paidParts + selectedParts) - upTo(paidParts) };
}

/**
 * Valor de quem paga agora. Quem fica com tudo o que falta paga o saldo, mesmo que a soma dos itens dê outro valor
 * (pagamento sem item marcado, valor digitado diferente, centavos). Ninguém paga mais que o saldo.
 */
export function selectionCents(lines: LineSplit[], balanceCents: number): number {
  const sum = lines.reduce((s, l) => s + l.selectedCents, 0);
  if (sum === 0) return 0;
  const takesTheRest = lines.every((l) => l.paidParts + l.selectedParts === l.totalParts);
  return takesTheRest ? balanceCents : Math.min(sum, balanceCents);
}

export function selectedShares(lines: LineSplit[]): Shares {
  return Object.fromEntries(lines.filter((l) => l.selectedParts > 0).map((l) => [l.id, reduce({ parts: l.selectedParts, of: l.divisor })]));
}

/** "2", "1/3", "1 e 1/2". */
export function formatShare(parts: number, of: number): string {
  const s = reduce({ parts, of });
  const whole = Math.floor(s.parts / s.of);
  const rest = s.parts % s.of;
  if (rest === 0) return String(whole);
  return whole > 0 ? `${whole} e ${rest}/${s.of}` : `${rest}/${s.of}`;
}

/** "1 X-Burguer, 1/3 Coca-Cola 2 L". */
export function describeSelection(lines: LineSplit[]): string {
  return lines
    .filter((l) => l.selectedParts > 0)
    .map((l) => `${formatShare(l.selectedParts, l.divisor)} ${l.name}`)
    .join(', ');
}

const LABEL_MAX = 30;

/** O rótulo do pagamento tem até 30 caracteres na API (06 §6.10). */
export function selectionLabel(lines: LineSplit[]): string {
  const text = describeSelection(lines);
  return text.length <= LABEL_MAX ? text : `${text.slice(0, LABEL_MAX - 1).trimEnd()}…`;
}
