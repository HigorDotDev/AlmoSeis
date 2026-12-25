/** Subtela `orders/[id]/history` (08 §8.9). */
import { Stack, useLocalSearchParams } from 'expo-router';

import { errorMessage } from '@/api/errors';
import {
  Button,
  Card,
  ErrorState,
  Row,
  Screen,
  Skeleton,
  Text,
} from '@/components/ui';
import { formatDateTime } from '@/lib/dates';
import { changeText, operationLabel } from '@/lib/auditText';
import { useTimeZone } from '@/stores/session';

import { useOrderHistory } from '../hooks';

export function HistoryScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const timeZone = useTimeZone();
  const history = useOrderHistory(id);
  const items = history.data?.pages.flatMap((p) => p.items) ?? [];
  return (
    <Screen>
      <Stack.Screen options={{ title: 'Histórico do pedido' }} />
      {history.isLoading ? <Skeleton /> : null}
      {history.isError ? <ErrorState message={errorMessage(history.error)} onRetry={() => void history.refetch()} /> : null}
      {items.map((h, i) => (
        <Card key={`${h.occurredAt}-${i}`}>
          <Row style={{ justifyContent: 'space-between' }}>
            <Text style={{ fontWeight: '700' }}>{operationLabel(h.operationType)}</Text>
            <Text variant="small" muted>
              {formatDateTime(h.occurredAt, timeZone)}
            </Text>
          </Row>
          <Text variant="small" muted>
            {h.actor?.displayName ?? (h.origin === 'WEB' ? 'Cliente, pelo site' : 'Sistema')}
          </Text>
          {changeText(h.before, h.after) ? <Text variant="small">{changeText(h.before, h.after)}</Text> : null}
        </Card>
      ))}
      {history.hasNextPage ? <Button title="Carregar mais" variant="secondary" onPress={() => void history.fetchNextPage()} loading={history.isFetchingNextPage} /> : null}
    </Screen>
  );
}
