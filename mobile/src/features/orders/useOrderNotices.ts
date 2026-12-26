/**
 * Avisos da operação em qualquer aba, com o app aberto (ADR-0036, complemento de 2026-12-26): faixa na tela + som.
 * - **Pedido novo** ou mudança que afeta o preparo: para quem vê a produção (`production.view`: cozinha, gerente, dono).
 * - **Pedido pronto** (a cozinha concluiu): para todo mundo que está no app.
 * - **Entrega pronta** e **saiu para entrega**: para o entregador (ADR-0067), que só recebe os eventos das entregas.
 * Só cala o aparelho que fez a ação: o mesmo usuário em outro aparelho (o tablet da cozinha) é avisado.
 */
import { router } from 'expo-router';
import { useEffect } from 'react';

import { wroteRecently } from '@/api/client';
import type { RealtimeEnvelope } from '@/api/types';
import { useOrderSound } from '@/features/production/orderSound';
import { onRealtimeEvent } from '@/features/realtime/realtime';
import { usePreferences } from '@/stores/preferences';
import { hasPermission, useSession } from '@/stores/session';
import { notice } from '@/stores/toast';

export type OrderNotice = { kind: 'kitchen' | 'ready' | 'courier'; text: string };

/** O aviso de um evento, ou `null`. Pedido por quilo não passa pela cozinha (RN-006.7). */
export function orderNoticeOf(e: Pick<RealtimeEnvelope, 'eventType' | 'data'>): OrderNotice | null {
  const d = e.data ?? {};
  const order = `#${String(d.orderNumber)}`;
  const label = typeof d.label === 'string' && d.label ? ` · ${d.label}` : '';
  if (e.eventType === 'OrderCreated' && d.orderType !== 'KILO') return { kind: 'kitchen', text: `Novo pedido ${order}${label}` };
  if (e.eventType === 'OrderAlertCreated' && d.affectsProduction === true) return { kind: 'kitchen', text: `O pedido ${order} mudou` };
  if (e.eventType === 'OrderStatusChanged' && d.to === 'COMPLETED') return { kind: 'ready', text: `Pedido ${order} pronto${label}` };
  if (e.eventType === 'OrderFulfillmentChanged' && d.to === 'OUT_FOR_DELIVERY') return { kind: 'courier', text: `Pedido ${order} saiu para entrega` };
  return null;
}

/** A ação foi feita neste aparelho? */
export const isOwnAction = (e: Pick<RealtimeEnvelope, 'actorEmployeeId'>, ownId: string | undefined): boolean =>
  !!e.actorEmployeeId && e.actorEmployeeId === ownId && wroteRecently();

export function useOrderNotices(): void {
  const ownId = useSession((s) => s.me?.employee.id);
  const kitchen = useSession((s) => hasPermission(s.me, 'production.view'));
  const seesOrders = useSession((s) => hasPermission(s.me, 'orders.view'));
  const sound = usePreferences((s) => s.orderSound);
  const { play: playNew } = useOrderSound('newOrder');
  const { play: playReady } = useOrderSound('orderReady');

  useEffect(
    () =>
      onRealtimeEvent((e) => {
        const n = orderNoticeOf(e);
        if (!n || isOwnAction(e, ownId) || (n.kind === 'kitchen' && !kitchen) || (n.kind === 'courier' && seesOrders)) return;
        notice(n.text, () => router.push(seesOrders ? `/orders/${e.entityId}` : '/entregas'));
        if (sound) (n.kind === 'kitchen' ? playNew : playReady)();
      }),
    [ownId, kitchen, seesOrders, sound, playNew, playReady],
  );
}
