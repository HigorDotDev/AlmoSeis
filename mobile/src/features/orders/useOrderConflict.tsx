/** `409 VersionConflict` numa escrita do pedido: guarda o pedido atual e mostra a folha "outra pessoa alterou" (ADR-0034). */
import { useState } from 'react';

import type { Order } from '@/api/types';
import { ConflictSheet } from '@/components/ui';

import { summarizeOrder } from './hooks';

export function useOrderConflict(onRedo?: () => void) {
  const [conflict, setConflict] = useState<{ current: Order | null } | null>(null);
  const close = onRedo ?? (() => setConflict(null));
  return {
    /** Chame com o resultado de toda escrita com `If-Match`. */
    check: (outcome: { kind: string; current?: unknown }) => {
      if (outcome.kind === 'conflict') setConflict({ current: (outcome.current as Order | undefined) ?? null });
    },
    sheet: <ConflictSheet visible={conflict !== null} summary={conflict?.current ? summarizeOrder(conflict.current) : []} onClose={close} onRedo={close} />,
  };
}
