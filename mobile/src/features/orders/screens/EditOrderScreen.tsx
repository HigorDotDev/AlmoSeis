/** Subtela `orders/[id]/edit` (08 §8.9). */
import { router, Stack } from 'expo-router';
import { useState } from 'react';
import { View } from 'react-native';

import type { Order } from '@/api/types';
import {
  Banner,
  Button,
  ConfirmDialog,
  MoneyInput,
  Row,
  Screen,
  SegmentedControl,
  Text,
  TextField,
} from '@/components/ui';
import { AddressFields } from '@/features/address/AddressFields';
import { addressIssues, cleanAddress, emptyAddress } from '@/features/address/address';
import { useSettings } from '@/features/session/hooks';
import { formatBRL, toCents } from '@/lib/money';
import { PHONE_ERROR, formatPhone, maskBR, phoneEdit } from '@/lib/phone';
import { usePermission, useSession } from '@/stores/session';

import {
  changeForChangeText,
  editedTotalCents,
  expectedPaymentChangeText,
  expectedPaymentEditIssues,
  expectedPaymentPatch,
  fieldMessage,
  serverAddressErrors,
  type ExpectedPayment,
} from '../delivery';
import { ExpectedPaymentFields } from '../deliveryComponents';
import { useUpdateOrder } from '../hooks';
import { isDispatched } from '../fulfillment';
import { hasModule } from '@/features/tenant/establishment';
import { useOrderConflict } from '../useOrderConflict';
import { OrderLoading, useLoadedOrder } from './loadedOrder';

/**
 * `PATCH /orders/{id}`: dados do pedido, não itens. Pago: só observação, mesa e comanda. Na entrega e na retirada,
 * também a forma prevista e o "troco para" até a quitação (ADR-0059 complementado em 2026-11-23, I1).
 */
export function EditOrderScreen() {
  const order = useLoadedOrder();
  const [reload, setReload] = useState(0);
  if (!order.data) return <OrderLoading query={order} />;
  return <EditOrder key={reload} order={order.data} onRedo={() => setReload((r) => r + 1)} />;
}

function EditOrder({ order, onRedo }: { order: Order; onRedo: () => void }) {
  // O pedido como estava ao abrir: outro aparelho pode mudá-lo no meio da edição, e aí o `If-Match` desta versão dá `409`
  // em vez de gravar por cima (ADR-0034). "Refazer" abre o formulário de novo com o pedido atual.
  const [o] = useState(order);
  const isPaid = order.isPaid;
  const canEditFee = usePermission('orders.delivery-fee.edit');
  const [name, setName] = useState(o.customer?.name ?? '');
  const [phone, setPhone] = useState(formatPhone(o.customer?.phoneNumber));
  const [fulfillment, setFulfillment] = useState(o.fulfillmentType);
  const [fee, setFee] = useState(o.deliveryFee);
  const [table, setTable] = useState(o.tableLabel ?? '');
  const [tab, setTab] = useState(o.tabNumber ?? '');
  const [notes, setNotes] = useState(o.notes ?? '');
  const [address, setAddress] = useState(o.deliveryAddress ?? emptyAddress());
  const [payment, setPayment] = useState<ExpectedPayment>({ expectedPaymentMethod: o.expectedPaymentMethod, changeFor: o.changeFor });
  const [tried, setTried] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const conflict = useOrderConflict(onRedo);
  const update = useUpdateOrder(o.id);
  const settings = useSettings();
  // Marmita e o delivery por telefone à la carte (entrega/retirada) editam cliente, atendimento e endereço; a comanda
  // do salão, mesa e comanda (06 §6.9 `PATCH /orders/{id}`).
  const phoneOrder = o.orderType === 'MARMITA' || (o.orderType === 'A_LA_CARTE' && o.fulfillmentType !== 'DINE_IN');
  const feeChanged = toCents(fee) !== toCents(o.deliveryFee);
  // Trocar o atendimento exige o módulo do novo atendimento (06 §6.9, ADR-0054 item 14): marmita → `MARMITA`; à la
  // carte em entrega/retirada → `DELIVERY`. Sem ele, a troca nem é oferecida (o servidor daria `403 ModuleNotEnabled`).
  const canSwitchFulfillment = useSession((s) => hasModule(s.me, o.orderType === 'MARMITA' ? 'MARMITA' : 'DELIVERY'));

  // Q-315: a taxa depois da criação só muda com `orders.delivery-fee.edit` (sem ela o campo nem vai; o servidor
  // responderia `403 PermissionDenied`). Só vai quando muda.
  const sentFee: string | undefined = !canEditFee || isPaid || !phoneOrder ? undefined : fulfillment === 'DELIVERY' ? (feeChanged ? fee : undefined) : o.fulfillmentType === 'DELIVERY' ? '0.00' : undefined;

  // Forma prevista e troco (I1): só na entrega/retirada não quitada; só vai o que mudou (`expectedPaymentPatch`).
  const paymentEditable = phoneOrder && !isPaid && fulfillment !== 'DINE_IN';
  const totalCents = editedTotalCents(o, fulfillment, sentFee, settings.data?.defaultDeliveryFee);
  const paymentBody = paymentEditable ? expectedPaymentPatch(o, payment, fulfillment) : {};
  const localIssues = paymentEditable ? expectedPaymentEditIssues(o, payment, fulfillment, totalCents, settings.data?.enabledPaymentMethods) : {};
  const shownIssues = tried ? localIssues : {};
  const typedPhone = phoneEdit(phone, o.customer?.phoneNumber);
  const phoneInvalid = phoneOrder && !isPaid && typedPhone.kind === 'invalid';

  // Só vai quando muda: o pedido de antes do CEP obrigatório (ADR-0066) continua editável no resto.
  const addressChanged = !o.deliveryAddress || JSON.stringify(cleanAddress(address)) !== JSON.stringify(cleanAddress(o.deliveryAddress));
  const addressProblems = phoneOrder && !isPaid && fulfillment === 'DELIVERY' && addressChanged ? addressIssues(address) : {};
  const serverAddress = serverAddressErrors(update.fieldErrors);

  const body = {
    ...(isPaid
      ? {}
      : phoneOrder
        ? {
            customerName: name.trim() || null,
            ...(typedPhone.kind === 'changed' ? { customerPhone: typedPhone.value } : {}),
            fulfillmentType: fulfillment,
            ...(fulfillment !== 'DELIVERY' ? { deliveryAddress: null } : addressChanged ? { deliveryAddress: cleanAddress(address) } : {}),
            ...(sentFee !== undefined ? { deliveryFee: sentFee } : {}),
            ...paymentBody,
          }
        : {}),
    tableLabel: table.trim() || null,
    tabNumber: tab.trim() || null,
    notes: notes.trim() || null,
  };

  return (
    <Screen>
      <Stack.Screen options={{ title: `Editar · #${o.orderNumber}` }} />
      {isPaid ? <Banner tone="info" text="Pedido quitado: só observação, mesa e comanda podem mudar." /> : null}
      {phoneOrder && !isPaid ? (
        <>
          <TextField label="Cliente" value={name} onChangeText={setName} />
          <TextField label="Telefone" value={phone} onChangeText={(t) => setPhone(maskBR(t))} keyboardType="phone-pad" error={(tried && phoneInvalid ? PHONE_ERROR : null) ?? fieldMessage(update.fieldErrors, 'customerPhone')} />
          {isDispatched(o.fulfillmentStatus) ? (
            // ADR-0046 item 19: trocar entrega ↔ retirada depois da saída → `409 OrderAlreadyDispatched`.
            <Banner tone="info" text={`${fulfillment === 'DELIVERY' ? 'Entrega' : 'Retirada'}: não muda depois que o pedido saiu.`} />
          ) : !canSwitchFulfillment ? (
            <Text muted testID="fulfillment-locked">
              {fulfillment === 'DELIVERY' ? 'Entrega' : 'Retirada'}: este estabelecimento não troca o atendimento deste pedido.
            </Text>
          ) : (
            <SegmentedControl
              value={fulfillment === 'DELIVERY' ? 'DELIVERY' : 'PICKUP'}
              onChange={(f) => setFulfillment(f)}
              options={[
                { value: 'PICKUP', label: 'Retirada' },
                { value: 'DELIVERY', label: 'Entrega' },
              ]}
            />
          )}
          {fulfillment === 'DELIVERY' ? (
            <>
              <AddressFields
                value={address}
                onChange={(patch) => setAddress((a) => ({ ...a, ...patch }))}
                errors={{
                  zipCode: (tried ? addressProblems.zipCode : null) ?? serverAddress.zipCode,
                  street: (tried ? addressProblems.street : null) ?? serverAddress.street,
                }}
              />
              {canEditFee ? (
                <MoneyInput label="Taxa de entrega" value={fee} onChange={setFee} />
              ) : (
                <Text muted testID="fee-locked">
                  Taxa de entrega: {formatBRL(o.deliveryFee)}. Depois de registrado, só gerente ou dono muda a taxa.
                </Text>
              )}
            </>
          ) : null}
          {paymentEditable ? (
            <ExpectedPaymentFields
              fulfillmentType={fulfillment === 'DELIVERY' ? 'DELIVERY' : 'PICKUP'}
              value={payment}
              onChange={setPayment}
              totalCents={totalCents}
              methods={settings.data?.enabledPaymentMethods}
              errors={{
                method: shownIssues.method ?? fieldMessage(update.fieldErrors, 'expectedPaymentMethod'),
                changeFor: shownIssues.changeFor ?? fieldMessage(update.fieldErrors, 'changeFor'),
              }}
            />
          ) : null}
        </>
      ) : null}
      {!phoneOrder ? (
        <Row>
          <View style={{ flex: 1 }}>
            <TextField label="Mesa" value={table} onChangeText={setTable} />
          </View>
          <View style={{ flex: 1 }}>
            <TextField label="Comanda" value={tab} onChangeText={setTab} />
          </View>
        </Row>
      ) : null}
      <TextField label="Observações" value={notes} onChangeText={setNotes} multiline />
      {update.error ? <Banner tone="danger" text={update.error} /> : null}
      <Button
        title="Salvar"
        onPress={() => {
          setTried(true);
          if (!phoneInvalid && !addressProblems.zipCode && !addressProblems.street && !localIssues.method && !localIssues.changeFor) setConfirm(true);
        }}
      />
      <ConfirmDialog
        visible={confirm}
        title="Salvar alterações?"
        lines={[
          { label: 'Pedido', value: `#${o.orderNumber}` },
          ...(sentFee !== undefined ? [{ label: 'Taxa de entrega', value: `${formatBRL(o.deliveryFee)} → ${formatBRL(sentFee)}` }] : []),
          ...('expectedPaymentMethod' in paymentBody && paymentBody.expectedPaymentMethod !== o.expectedPaymentMethod
            ? [{ label: 'Forma prevista', value: expectedPaymentChangeText(o.expectedPaymentMethod, paymentBody.expectedPaymentMethod ?? null) }]
            : []),
          ...('changeFor' in paymentBody ? [{ label: 'Troco para', value: changeForChangeText(o.changeFor, paymentBody.changeFor ?? null) }] : []),
          // Saindo de dinheiro, o servidor apaga o "troco para" gravado (06 §6.9).
          ...(o.changeFor && paymentBody.expectedPaymentMethod !== undefined && paymentBody.expectedPaymentMethod !== 'CASH' ? [{ label: 'Troco para', value: changeForChangeText(o.changeFor, null) }] : []),
        ]}
        confirmLabel="Salvar alterações"
        {...update.dialog}
        onCancel={() => setConfirm(false)}
        onConfirm={async () => {
          const outcome = await update.run({ body, version: o.version });
          setConfirm(false);
          if (outcome.kind === 'confirmed') router.back();
          conflict.check(outcome);
        }}
      />
      {conflict.sheet}
    </Screen>
  );
}
