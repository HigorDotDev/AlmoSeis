/** Subtela `orders/[id]/alerts` (08 §8.9). */
import { router, Stack, useLocalSearchParams } from 'expo-router';

import { errorMessage } from '@/api/errors';
import {
  Banner,
  Button,
  Card,
  EmptyState,
  Screen,
  Skeleton,
  Text,
} from '@/components/ui';
import { formatDateTime } from '@/lib/dates';
import { useTimeZone } from '@/stores/session';

import { useAcknowledgeAlerts, useOrderAlerts } from '../hooks';

/** RF-008: mudanças não vistas por quem chama; "Ciente" vale só para essa pessoa (RN-008.7). */
export function AlertsScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const timeZone = useTimeZone();
  const alerts = useOrderAlerts(id);
  const ack = useAcknowledgeAlerts(id);
  return (
    <Screen>
      <Stack.Screen options={{ title: 'Mudanças no pedido' }} />
      {alerts.isLoading ? <Skeleton /> : null}
      {alerts.data?.length === 0 ? <EmptyState icon="checkmark-done-outline" title="Nada novo" /> : null}
      {alerts.data?.map((a) => (
        <Card key={a.eventId}>
          <Text style={{ fontWeight: '700' }}>{a.summary}</Text>
          <Text variant="small" muted>
            {a.actor?.displayName ?? 'Sistema'} · {formatDateTime(a.occurredAt, timeZone)}
            {a.affectsProduction ? ' · afeta a cozinha' : ''}
          </Text>
        </Card>
      ))}
      {ack.error ? <Banner tone="danger" text={errorMessage(ack.error)} /> : null}
      {alerts.data?.length ? (
        <Button title="Ciente" icon="checkmark" loading={ack.isPending} onPress={() => ack.mutate(alerts.data!.map((a) => a.eventId), { onSuccess: () => router.back() })} />
      ) : null}
    </Screen>
  );
}
