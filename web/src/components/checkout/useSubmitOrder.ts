'use client';

import { useRouter } from 'next/navigation';
import { useEffect, useRef, useState } from 'react';
import { browserApi } from '@/lib/api/client';
import type { DeliveryQuote, PlacedWebOrder, PublicStore, RecalculatedCart } from '@/lib/api/types';
import type { Cart } from '@/lib/cart';
import { applyCartChanged } from '@/lib/cart-order';
import type { CartPreview } from '@/lib/cart-preview';
import { buildOrderRequest, interpretSubmitFailure, splitFieldErrors, validateCheckout, type FieldErrors } from '@/lib/checkout';
import { normalizeAddressInput } from '@/lib/delivery';
import { keyForAttempt } from '@/lib/idempotency';
import { clearCustomer, loadCart, loadCustomer, loadPendingSubmission, saveCart, saveCustomer, saveOrder, savePendingSubmission } from '@/lib/storage';
import { CAPTCHA_WAIT_TEXT, type Captcha } from './useCaptcha';
import type { CheckoutFormState } from './useCheckoutForm';
import { useCountdown } from './useCountdown';
import type { DeliveryQuoteState } from './useDeliveryQuote';

export interface CheckoutMessage {
  tone: 'danger' | 'warning' | 'success';
  text: string;
}

interface Options {
  store: PublicStore;
  cart: Cart;
  updateCart: (fn: (cart: Cart) => Cart) => void;
  /** `null`: sem cardápio, não dá para enviar. */
  preview: CartPreview | null;
  cartHasIssues: boolean;
  fields: CheckoutFormState;
  delivery: DeliveryQuoteState;
  captcha: Captcha;
  refreshStore: () => Promise<unknown>;
}

/** Envio do pedido (§6.19): confere, manda com a mesma chave em todo reenvio do mesmo corpo e trata cada resposta. */
export function useSubmitOrder({ store, cart, updateCart, preview, cartHasIssues, fields, delivery, captcha, refreshStore }: Options) {
  const router = useRouter();
  const { slug } = store;
  const [message, setMessage] = useState<CheckoutMessage | null>(null);
  const [submitting, setSubmitting] = useState(false);
  /** Por `id` da linha: a posição muda quando o cliente tira um item. */
  const [lineErrors, setLineErrors] = useState<Record<string, string>>({});
  /** 422 em `items` ou `orderType` (um tipo por pedido, pelo menos 1 prato ou combo). */
  const [itemsError, setItemsError] = useState<string | null>(null);
  const [cartChanged, setCartChanged] = useState<{ cart: RecalculatedCart; sentLineIds: string[] } | null>(null);
  const [quoteChanged, setQuoteChanged] = useState<DeliveryQuote | null>(null);
  /** O cliente confirmou a taxa nova: reenvia assim que houver um token novo do Turnstile. */
  const [resubmit, setResubmit] = useState(false);
  const retry = useCountdown();

  function clearItemErrors() {
    setLineErrors({});
    setItemsError(null);
  }

  /** Falta algo que a página consegue ver antes do envio: aponta os campos e devolve o aviso. */
  function findBlocker(checked: CartPreview): CheckoutMessage | null {
    const errors: FieldErrors = validateCheckout(
      { ...fields.form, deliveryQuoteId: delivery.quote?.quoteId ?? null },
      checked,
      store.limits.notesMaxLength,
      delivery.isDelivery ? delivery.state : 'none',
    );
    fields.setErrors(errors);
    const count = Object.keys(errors).length;
    if (count === 1 && errors.deliveryQuoteId) return { tone: 'danger', text: errors.deliveryQuoteId };
    if (count > 0 || cartHasIssues) return { tone: 'danger', text: 'Confira os campos destacados.' };
    return captcha.waiting ? { tone: 'warning', text: CAPTCHA_WAIT_TEXT } : null;
  }

  function finish(placed: PlacedWebOrder) {
    const { form, remember } = fields;
    saveOrder(slug, {
      trackingToken: placed.trackingToken,
      submittedAt: new Date().toISOString(),
      trackingExpiresAt: placed.trackingExpiresAt,
      totalAmount: placed.totalAmount,
      cart: loadCart(slug),
    });
    if (remember) {
      saveCustomer(slug, {
        name: form.name.trim(),
        phone: form.phone,
        address: delivery.isDelivery ? normalizeAddressInput(form.address) : (loadCustomer(slug)?.address ?? null),
        paymentMethod: form.paymentMethod,
      });
    } else {
      clearCustomer(slug);
    }
    savePendingSubmission(slug, null);
    saveCart(slug, { lines: [] });
    router.push(`/${slug}/pedido/${placed.trackingToken}?enviado=1`);
  }

  async function submit() {
    if (submitting || !preview) return;
    setMessage(null);
    clearItemErrors();
    const blocker = findBlocker(preview);
    if (blocker) {
      setMessage(blocker);
      return;
    }

    const sentLineIds = cart.lines.map((l) => l.id);
    const body = buildOrderRequest({ ...fields.form, deliveryQuoteId: delivery.quote?.quoteId ?? null }, cart, preview);
    // Mesma chave em todo reenvio do mesmo corpo, inclusive depois de recarregar a página (§6.19). Corpo diferente
    // (taxa nova, carrinho recalculado, cliente editou) → chave nova.
    const attempt = keyForAttempt(JSON.stringify(body), loadPendingSubmission(slug));
    savePendingSubmission(slug, attempt);

    setSubmitting(true);
    const result = await browserApi().placeOrder(slug, body, { idempotencyKey: attempt.idempotencyKey, turnstileToken: captcha.takeToken() });
    if (result.ok) {
      finish(result.data);
      return;
    }

    setSubmitting(false);
    const outcome = interpretSubmitFailure(result);
    setMessage({ tone: outcome.kind === 'fieldErrors' ? 'danger' : 'warning', text: outcome.message });
    switch (outcome.kind) {
      case 'cartChanged':
        setCartChanged({ cart: outcome.cart, sentLineIds });
        void refreshStore();
        break;
      case 'quoteChanged':
        setQuoteChanged(outcome.quote);
        break;
      case 'deliveryFailed':
        delivery.discard();
        delivery.setOfferPickup(store.pickupAvailable);
        fields.setErrors(outcome.errors);
        break;
      case 'fieldErrors': {
        // `items[i].*` (inclusive `items[i].dishSizeId` e `items[i].parts[k].beverageFlavorId`) vai para a linha.
        const { lines, items, fields: fieldErrors } = splitFieldErrors(outcome.errors);
        if (fieldErrors.deliveryQuoteId || Object.keys(fieldErrors).some((k) => k.startsWith('deliveryAddress.'))) {
          // Cotação inexistente (9a) ou endereço não localizado no recálculo (9b): cotar de novo.
          delivery.discard();
          fieldErrors.deliveryQuoteId ??= 'Calcule a entrega de novo.';
        }
        fields.setErrors(fieldErrors);
        setItemsError(items);
        setLineErrors(Object.fromEntries(Object.entries(lines).map(([index, text]) => [sentLineIds[Number(index)] ?? index, text])));
        break;
      }
      case 'storeUnavailable':
        void refreshStore();
        break;
      case 'rateLimited':
        retry.start(outcome.retryAfterSeconds);
        break;
      case 'captcha':
      case 'tooManyPending':
      case 'message':
        if (result.kind === 'problem' && result.problem.errorCode === 'IdempotencyKeyReused') savePendingSubmission(slug, null);
        setMessage({ tone: 'danger', text: outcome.message });
        break;
      case 'network':
        break;
    }
  }

  // Reenvio depois de confirmar a taxa nova: espera o token novo do Turnstile.
  const submitRef = useRef(submit);
  submitRef.current = submit;
  useEffect(() => {
    if (resubmit && !submitting && !captcha.waiting) {
      setResubmit(false);
      void submitRef.current();
    }
  }, [resubmit, submitting, captcha.waiting]);

  return {
    message,
    setMessage,
    submitting,
    secondsLeft: retry.secondsLeft,
    /** Enviando, em espera ou com uma mudança que o cliente ainda não aceitou. */
    blocked: submitting || resubmit || retry.secondsLeft > 0 || cartChanged !== null || quoteChanged !== null,
    lineErrors,
    itemsError,
    cartChanged: cartChanged?.cart ?? null,
    quoteChanged,
    submit,

    /** Mexeu nos itens: o recálculo e os erros da API eram do carrinho de antes. */
    editCart(change: (cart: Cart) => Cart) {
      updateCart(change);
      clearItemErrors();
      if (cartChanged) {
        setCartChanged(null);
        setMessage(null);
      }
    },

    async acceptCartChange() {
      if (!cartChanged) return;
      updateCart((c) => applyCartChanged(c, cartChanged.cart, cartChanged.sentLineIds));
      setCartChanged(null);
      await refreshStore();
      setMessage({ tone: 'success', text: 'Pedido atualizado. Confira os valores e toque em "Enviar pedido".' });
    },

    acceptQuoteChange() {
      if (!quoteChanged) return;
      delivery.accept(quoteChanged);
      setQuoteChanged(null);
      setMessage(null);
      setResubmit(true);
    },

    /** O cliente desistiu da entrega: a taxa nova e o aviso dela não valem mais. */
    dropQuoteChange() {
      setQuoteChanged(null);
      setMessage(null);
    },
  };
}
