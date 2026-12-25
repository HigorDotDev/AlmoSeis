import { useState } from 'react';

/**
 * Versão em que o formulário foi aberto: é ela que vai no `If-Match`, mesmo que o cache recarregue no meio da edição.
 * Assim a mudança de outro aparelho dá `409` em vez de ser sobrescrita (ADR-0034).
 */
export function useBaseVersion(initial: number) {
  const [version, set] = useState(initial);
  return {
    version,
    set,
    /** Outra gravação desta tela foi de `sent` para `saved`: só avança se `sent` era a base (senão, alguém mexeu no meio). */
    follow: (sent: number, saved: number) => set((v) => (v === sent ? saved : v)),
  };
}
