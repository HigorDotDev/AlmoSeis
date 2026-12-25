/** Banco de itens prontos (ADR-0064, 06 §6.5). */
import { useQuery, useQueryClient } from '@tanstack/react-query';

import { apiRequest } from '@/api/client';
import { critical } from '@/api/critical';
import { qk } from '@/api/queryKeys';
import type { ImportStarterItemsBody, StarterImport, StarterItems } from '@/api/types';
import { invalidateForPath } from '@/features/sync/operations';
import { useCriticalMutation } from '@/features/sync/useCriticalMutation';

/** Sempre relido ao abrir: o que já está no cardápio muda em outras telas. */
export function useStarterItems(enabled: boolean) {
  return useQuery({ queryKey: qk.starterItems, queryFn: async () => (await apiRequest<StarterItems>('GET', '/starter-items')).data, enabled, staleTime: 0 });
}

/** Tudo ou nada [I], com a mesma chave no reenvio (08 §8.5). */
export function useImportStarterItems(onImported: (result: StarterImport) => void) {
  const client = useQueryClient();
  return useCriticalMutation<ImportStarterItemsBody, StarterImport>({
    request: (body) => critical.importStarterItems(body),
    describe: (body) => `Adicionar ${body.items.length} itens prontos ao cardápio`,
    onConfirmed: (result) => {
      invalidateForPath(client, '/starter-items/import');
      onImported(result);
    },
  });
}
