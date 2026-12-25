/** Subtela `orders/[id]/weighings` (08 §8.9). */
import { router, Stack } from 'expo-router';
import { useState } from 'react';

import {
  Banner,
  Button,
  ConfirmDialog,
  IconButton,
  Row,
  Screen,
  Text,
  WeightInput,
} from '@/components/ui';
import { useSettings } from '@/features/session/hooks';
import { formatBRL } from '@/lib/money';
import { gramsToKgLabel, previewKiloAmountCents } from '@/lib/weight';
import { useIsOnline } from '@/stores/connectivity';
import { useCanWrite } from '@/stores/session';

import { useAddWeighings } from '../hooks';
import { useOrderConflict } from '../useOrderConflict';
import { OrderLoading, useLoadedOrder } from './loadedOrder';

/** Pesagens adicionais de uma comanda de quilo. */
export function WeighingsScreen() {
  const order = useLoadedOrder();
  const settings = useSettings();
  const online = useIsOnline();
  const [weighings, setWeighings] = useState<number[]>([]);
  const [grams, setGrams] = useState<number | null>(null);
  const [inputKey, setInputKey] = useState(0);
  const [confirm, setConfirm] = useState(false);
  const conflict = useOrderConflict();
  const canEdit = useCanWrite('orders.edit');
  const add = useAddWeighings(order.data, () => router.back());
  if (!order.data) return <OrderLoading query={order} />;
  const o = order.data;
  const price = settings.data?.kiloPricePerKg ?? null;

  return (
    <Screen>
      <Stack.Screen options={{ title: `Pesagem · #${o.orderNumber}` }} />
      {!price ? <Banner tone="warning" text="Configure o preço do quilo." /> : <Text muted>Preço vigente: {formatBRL(price)}/kg</Text>}
      <WeightInput key={inputKey} label="Peso no prato" onChange={setGrams} autoFocus />
      <Button
        title="Adicionar"
        variant="secondary"
        disabled={grams === null}
        onPress={() => {
          setWeighings([...weighings, grams!]);
          setGrams(null);
          setInputKey((k) => k + 1);
        }}
      />
      {weighings.map((g, i) => (
        <Row key={`${g}-${i}`} style={{ justifyContent: 'space-between' }}>
          <Text>{gramsToKgLabel(g)}</Text>
          <Text>{price ? formatBRL(previewKiloAmountCents(g, price)) : '—'}</Text>
          <IconButton icon="trash-outline" label="Remover" onPress={() => setWeighings(weighings.filter((_, j) => j !== i))} />
        </Row>
      ))}
      {add.error ? <Banner tone="danger" text={add.error} /> : null}
      {add.state === 'unknown' ? <Banner tone="warning" text="Não sabemos se as pesagens foram registradas. Verificando…" /> : null}
      <Button title="Registrar pesagens" disabled={weighings.length === 0 || !online || !price || !canEdit || add.busy} onPress={() => setConfirm(true)} />
      <ConfirmDialog
        visible={confirm}
        title="Registrar pesagens?"
        lines={weighings.map((g, i) => ({ label: `Pesagem ${i + 1}: ${gramsToKgLabel(g)}`, value: price ? formatBRL(previewKiloAmountCents(g, price)) : '—' }))}
        confirmLabel="Registrar pesagens"
        {...add.dialog}
        onCancel={() => setConfirm(false)}
        onConfirm={async () => {
          const outcome = await add.run({ weighings: weighings.map((weightGrams) => ({ weightGrams })), version: o.version });
          conflict.check(outcome);
          setConfirm(false);
        }}
      />
      {conflict.sheet}
    </Screen>
  );
}
