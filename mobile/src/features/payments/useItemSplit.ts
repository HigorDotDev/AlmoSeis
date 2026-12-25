/** Estado da divisão por itens do Receber: o que já foi pago, em quantas partes e o que a pessoa da vez vai pagar. */
import { useState } from 'react';

import type { Order } from '@/api/types';
import { toCents } from '@/lib/money';
import { useItemPayments } from '@/stores/itemPayments';

import { useOrderPayments } from './hooks';
import { lineSplit, splitLines, type LineSplit } from './itemSplit';

export interface ItemSplitState {
  lines: LineSplit[];
  /** Recebido sem item marcado (outro aparelho, valor livre): abate do saldo, mas não se sabe de qual item. */
  unassignedCents: number;
  select(lineId: string, parts: number): void;
  divide(line: LineSplit, divisor: number): void;
  selectAll(): void;
  clear(): void;
}

export function useItemSplit(order: Order): ItemSplitState {
  const known = useItemPayments((s) => s.payments);
  const payments = useOrderPayments(order.id).data ?? [];
  const [divisors, setDivisors] = useState<Record<string, number>>({});
  const [selected, setSelected] = useState<Record<string, number>>({});

  // O estorno devolve os itens daquele pagamento para a conta.
  const reversed = new Set(payments.filter((p) => p.status === 'REVERSED').map((p) => p.id));
  const covered = known.filter((k) => k.orderId === order.id && !reversed.has(k.paymentId));
  const assigned = new Set(covered.map((k) => k.paymentId));
  const shares = covered.map((k) => k.shares);
  const lines = splitLines(order).map((l) => lineSplit(l, shares, divisors[l.id], selected[l.id] ?? 0));

  return {
    lines,
    unassignedCents: payments.filter((p) => p.status !== 'REVERSED' && !assigned.has(p.id)).reduce((sum, p) => sum + toCents(p.amount), 0),
    select: (lineId, parts) => setSelected((s) => ({ ...s, [lineId]: parts })),
    divide: (line, divisor) => {
      setDivisors((d) => ({ ...d, [line.id]: divisor }));
      // Quem já tinha marcado o item fica com uma das partes novas.
      setSelected((s) => ({ ...s, [line.id]: line.selectedParts > 0 ? 1 : 0 }));
    },
    selectAll: () => setSelected(Object.fromEntries(lines.map((l) => [l.id, l.totalParts - l.paidParts]))),
    clear: () => setSelected({}),
  };
}
