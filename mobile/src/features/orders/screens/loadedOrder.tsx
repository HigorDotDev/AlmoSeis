/** Pedido da rota, para as subtelas de `orders/[id]`. */
import { useLocalSearchParams } from 'expo-router';
import { View } from 'react-native';

import { errorMessage } from '@/api/errors';
import {
  ErrorState,
  Skeleton,
  space,
} from '@/components/ui';

import { useOrder } from '../hooks';

export function useLoadedOrder() {
  const { id } = useLocalSearchParams<{ id: string }>();
  return useOrder(id);
}

export function OrderLoading({ query }: { query: ReturnType<typeof useOrder> }) {
  if (query.isLoading) return <View style={{ padding: space.lg }}><Skeleton lines={4} /></View>;
  return <ErrorState message={errorMessage(query.error)} onRetry={() => void query.refetch()} />;
}
