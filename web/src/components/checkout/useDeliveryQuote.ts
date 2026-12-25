'use client';

import { useEffect, useState } from 'react';
import { browserApi } from '@/lib/api/client';
import type { DeliveryQuote, PublicStore } from '@/lib/api/types';
import {
  addressFingerprint,
  interpretQuoteFailure,
  normalizeAddressInput,
  quoteState,
  validateAddress,
  type QuotedAddress,
} from '@/lib/delivery';
import { parseMoney } from '@/lib/money';
import { CAPTCHA_WAIT_TEXT, type Captcha } from './useCaptcha';
import type { CheckoutFormState } from './useCheckoutForm';
import { useCountdown } from './useCountdown';

interface Options {
  store: PublicStore;
  fields: CheckoutFormState;
  captcha: Captcha;
  refreshStore: () => void;
}

/** Cotação da entrega (ADR-0048): pede, guarda para qual endereço vale e avisa quando deixa de valer. */
export function useDeliveryQuote({ store, fields, captcha, refreshStore }: Options) {
  const { address, fulfillmentType } = fields.form;
  const [quoted, setQuoted] = useState<QuotedAddress | null>(null);
  const [now, setNow] = useState(() => Date.now());
  const [quoting, setQuoting] = useState(false);
  /** Entrega impossível agora (fora da área, provedor fora do ar): mostra o atalho "Retirar no local". */
  const [offerPickup, setOfferPickup] = useState(false);
  const retry = useCountdown();

  // A cotação vale 15 min: confere a cada 15 s.
  useEffect(() => {
    if (!quoted) return;
    const timer = setInterval(() => setNow(Date.now()), 15_000);
    return () => clearInterval(timer);
  }, [quoted]);

  const isDelivery = fulfillmentType === 'DELIVERY';
  // Mudar rua, número, bairro, cidade ou CEP invalida a cotação ('stale'); complemento e referência não.
  const state = quoteState(quoted, address, now);
  const showError = (message: string) => fields.mergeErrors({ deliveryQuoteId: message });

  function accept(quote: DeliveryQuote) {
    setQuoted({ quote, fingerprint: addressFingerprint(address) });
    setNow(Date.now());
  }

  async function calculate() {
    const addressErrors = validateAddress(address);
    if (Object.keys(addressErrors).length > 0) {
      fields.mergeErrors({ ...addressErrors, deliveryQuoteId: 'Revise o endereço para calcular a entrega.' });
      return;
    }
    if (captcha.waiting) {
      showError(CAPTCHA_WAIT_TEXT);
      return;
    }
    setQuoting(true);
    setOfferPickup(false);
    const result = await browserApi().quoteDelivery(store.slug, normalizeAddressInput(address), { turnstileToken: captcha.takeToken() });
    setQuoting(false);
    if (result.ok) {
      // `address` é o de quando o cliente tocou: se ele mudou no meio, a cotação já nasce vencida ('stale').
      accept(result.data);
      fields.mergeErrors({ deliveryQuoteId: undefined });
      return;
    }
    setQuoted(null);
    const outcome = interpretQuoteFailure(result);
    if (outcome.kind === 'address') fields.mergeErrors(outcome.errors);
    showError(outcome.message);
    if (outcome.kind === 'outOfArea' || outcome.kind === 'unavailable') setOfferPickup(store.pickupAvailable);
    if (outcome.kind === 'rateLimited') retry.start(outcome.retryAfterSeconds);
    if (outcome.kind === 'storeUnavailable') refreshStore();
  }

  return {
    isDelivery,
    quote: quoted?.quote ?? null,
    state,
    feeCents: isDelivery && quoted && state === 'valid' ? parseMoney(quoted.quote.deliveryFee) : 0,
    quoting,
    secondsLeft: retry.secondsLeft,
    offerPickup: offerPickup && store.pickupAvailable,
    calculate,
    /** O endereço não mudou, a taxa sim (a API recalculou no envio): a cotação nova vale para ele. */
    accept,
    /** A API recusou a cotação no envio: cotar de novo. */
    discard: () => setQuoted(null),
    setOfferPickup,
  };
}

export type DeliveryQuoteState = ReturnType<typeof useDeliveryQuote>;
