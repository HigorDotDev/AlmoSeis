/**
 * Aba "Entregas" do entregador (ADR-0067, 08 §8.9): as entregas que saíram e as prontas esperando sair, do telefone e do
 * site. Mostra só o que a entrega precisa (quem, onde, o que e quanto cobrar) e a única ação dele é marcar "Entregue".
 * O dinheiro recebido na porta é registrado pelo caixa, no restaurante.
 */
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Linking, RefreshControl, ScrollView, View } from 'react-native';

import { versioned } from '@/api/critical';
import { ordersApi } from '@/api/endpoints/orders';
import { errorMessage } from '@/api/errors';
import { qk } from '@/api/queryKeys';
import type { Address, Delivery } from '@/api/types';
import { Banner, Button, Card, ConfirmDialog, EmptyState, ErrorState, Row, Section, Skeleton, space, Text, useColors, WEB_CONTENT_MAX } from '@/components/ui';
import { addressText } from '@/features/address/address';
import { DeliveryCodeField, useDeliveryCode } from '@/features/delivery/deliveryCode';
import { changeToCarryText } from '@/features/orders/delivery';
import { useCriticalMutation } from '@/features/sync/useCriticalMutation';
import { formatBRL, toCents } from '@/lib/money';
import { formatPhone } from '@/lib/phone';
import { paymentMethodNames } from '@/lib/strings';
import { useIsOnline } from '@/stores/connectivity';
import { useCanWrite } from '@/stores/session';
import { toast } from '@/stores/toast';

/** Busca do endereço no aplicativo de mapas do aparelho. Complemento e referência ficam de fora: confundem a busca. */
export function mapsSearchUrl(a: Address): string {
  const query = [a.street, a.number, a.neighborhood, a.city, a.state, a.zipCode].filter(Boolean).join(', ');
  return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(query)}`;
}

/** "Cobrar R$ 55,00 em dinheiro" ou "Já está pago". */
export function collectText(d: Pick<Delivery, 'amountDue' | 'expectedPaymentMethod'>): string {
  if (toCents(d.amountDue) === 0) return 'Já está pago. Não cobre nada.';
  const method = d.expectedPaymentMethod ? ` · ${paymentMethodNames[d.expectedPaymentMethod]}` : '';
  return `Cobrar ${formatBRL(d.amountDue)}${method}`;
}

export default function CourierTab() {
  const c = useColors();
  const query = useQuery({
    queryKey: qk.deliveries,
    queryFn: async () => (await ordersApi.deliveries()).data.items,
    staleTime: 15_000,
    refetchInterval: 30_000,
  });
  const [target, setTarget] = useState<Delivery | null>(null);
  const items = query.data ?? [];
  const out = items.filter((d) => d.fulfillmentStatus === 'OUT_FOR_DELIVERY');
  const ready = items.filter((d) => d.fulfillmentStatus !== 'OUT_FOR_DELIVERY');

  return (
    <View style={{ flex: 1, backgroundColor: c.bg }}>
      <ScrollView
        contentContainerStyle={[{ padding: space.lg, gap: space.lg }, WEB_CONTENT_MAX]}
        refreshControl={<RefreshControl refreshing={query.isRefetching} onRefresh={() => void query.refetch()} />}
      >
        {query.isLoading ? <Skeleton /> : null}
        {query.isError ? <ErrorState message={errorMessage(query.error)} onRetry={() => void query.refetch()} /> : null}
        {query.data && items.length === 0 ? <EmptyState icon="bicycle-outline" title="Nenhuma entrega agora" /> : null}
        {out.length ? (
          <Section title="Saiu para entrega">
            {out.map((d) => (
              <DeliveryCard key={d.orderId} delivery={d} onDeliver={() => setTarget(d)} />
            ))}
          </Section>
        ) : null}
        {ready.length ? (
          <Section title="Prontos, esperando sair">
            {ready.map((d) => (
              <DeliveryCard key={d.orderId} delivery={d} />
            ))}
          </Section>
        ) : null}
      </ScrollView>
      {target ? <DeliverDialog key={target.orderId} delivery={target} onClose={() => setTarget(null)} /> : null}
    </View>
  );
}

function DeliveryCard({ delivery: d, onDeliver }: { delivery: Delivery; onDeliver?: () => void }) {
  const online = useIsOnline();
  const canDeliver = useCanWrite('deliveries.complete');
  const paid = toCents(d.amountDue) === 0;
  const change = changeToCarryText({ expectedPaymentMethod: d.expectedPaymentMethod, changeFor: d.changeFor, balance: d.amountDue, isPaid: paid, totalAmount: d.totalAmount });
  return (
    <Card style={{ gap: space.sm }}>
      <Text variant="subtitle">
        #{d.orderNumber} · {d.customerName}
      </Text>
      <Text>{addressText(d.address)}</Text>
      <Text variant="small" muted>
        {d.items.map((i) => `${i.quantity}× ${i.name}`).join(', ')}
      </Text>
      {d.notes ? <Banner tone="info" text={d.notes} /> : null}
      <Text style={{ fontWeight: '700' }}>{collectText(d)}</Text>
      {change ? <Text variant="small">{change}</Text> : null}
      <Row style={{ flexWrap: 'wrap' }}>
        <Button title="Ver no mapa" icon="map-outline" variant="secondary" onPress={() => void Linking.openURL(mapsSearchUrl(d.address))} style={{ flexGrow: 1 }} />
        {d.customerPhone ? (
          <Button
            title="Ligar"
            icon="call-outline"
            variant="secondary"
            accessibilityLabel={`Ligar para ${d.customerName}, ${formatPhone(d.customerPhone)}`}
            onPress={() => void Linking.openURL(`tel:${d.customerPhone}`)}
            style={{ flexGrow: 1 }}
          />
        ) : null}
      </Row>
      {onDeliver && canDeliver ? <Button title="Entregue" icon="checkmark-done-outline" disabled={!online} onPress={onDeliver} testID={`deliver-${d.orderNumber}`} /> : null}
    </Card>
  );
}

function DeliverDialog({ delivery: d, onClose }: { delivery: Delivery; onClose: () => void }) {
  const client = useQueryClient();
  const refresh = () => void client.invalidateQueries({ queryKey: qk.deliveries });
  const code = useDeliveryCode();
  const complete = useCriticalMutation<string | undefined, null>({
    request: (deliveryCode) => versioned.completeDelivery(d.orderId, d.version, deliveryCode),
    describe: () => `Entregue: pedido #${d.orderNumber}`,
    idempotent: false,
    onConfirmed: refresh,
    onConflict: refresh,
    onRejected: () => refresh(),
    successMessage: () => `Pedido #${d.orderNumber} entregue`,
  });
  return (
    <ConfirmDialog
      visible
      title={`Entregar o pedido #${d.orderNumber}?`}
      lines={[
        { label: 'Cliente', value: d.customerName },
        { label: 'Pagamento', value: collectText(d) },
      ]}
      description={toCents(d.amountDue) > 0 ? 'Leve o dinheiro ao caixa: é ele quem registra o pagamento.' : undefined}
      confirmLabel="Entregue"
      {...complete.dialog}
      onCancel={() => {
        complete.reset();
        onClose();
      }}
      onConfirm={async () => {
        const proof = d.requiresCode ? code.proof() : {};
        if (!proof) return;
        const outcome = await complete.run(proof.deliveryCode);
        if (outcome.kind === 'confirmed') onClose();
        if (outcome.kind === 'conflict') {
          toast('O pedido mudou enquanto você conferia. Confira e refaça.', 'info');
          onClose();
        }
      }}
    >
      {d.requiresCode ? <DeliveryCodeField input={code} /> : null}
    </ConfirmDialog>
  );
}
