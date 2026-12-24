import { router } from 'expo-router';

import { Button } from '@/components/ui';

/** Entrada do banco de itens prontos nas telas de cadastro (ADR-0064 item 3); só para quem tem `catalog.manage`. */
export function StarterItemsButton() {
  return <Button title="Adicionar itens prontos" icon="sparkles-outline" variant="secondary" onPress={() => router.push('/menu/starter-items')} />;
}
