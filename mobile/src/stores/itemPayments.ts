/**
 * Quais itens cada pagamento cobriu, na divisão por itens (ADR-0021). A API não vincula pagamento a item: isto é memória
 * deste aparelho, para a próxima pessoa não ver de novo o que já foi pago, mesmo saindo da tela. Só ids e frações.
 */
import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';

import { preferencesStorage } from '@/db/kvStorage';
import type { Shares } from '@/features/payments/itemSplit';

export interface ItemPayment {
  orderId: string;
  paymentId: string;
  shares: Shares;
}

/** Os mais antigos saem: a divisão acontece em minutos, e a lista não pode crescer para sempre. */
const KEEP = 300;

interface ItemPaymentsState {
  payments: ItemPayment[];
  add(payment: ItemPayment): void;
}

export const useItemPayments = create<ItemPaymentsState>()(
  persist(
    (set) => ({
      payments: [],
      add: (payment) => set((s) => ({ payments: [...s.payments, payment].slice(-KEEP) })),
    }),
    { name: 'deliverei.itemPayments', storage: createJSONStorage(() => preferencesStorage) },
  ),
);
