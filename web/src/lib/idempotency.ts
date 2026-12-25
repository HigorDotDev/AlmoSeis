import type { PendingSubmission } from './storage';
import { newUuid } from './uuid';

/**
 * A chave nasce no primeiro toque em "Enviar pedido" e é reaproveitada em todo reenvio do **mesmo** corpo (§6.19).
 * Se o corpo mudou (o cliente editou o pedido ou confirmou o carrinho recalculado), é outra tentativa: chave nova,
 * senão a API responderia `422 IdempotencyKeyReused`.
 */
export function keyForAttempt(bodyJson: string, pending: PendingSubmission | null): PendingSubmission {
  if (pending && pending.bodyJson === bodyJson) return pending;
  return { idempotencyKey: newUuid(), bodyJson };
}
