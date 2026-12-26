'use client';

import { useEffect, useState } from 'react';
import type { DeliveryAddressInput, PublicStore } from '@/lib/api/types';
import { EMPTY_ADDRESS, type CheckoutForm, type FieldErrors } from '@/lib/checkout';
import { maskPhone } from '@/lib/phone';
import { loadCustomer } from '@/lib/storage';

/** O que o cliente digita. A cotação da entrega fica em `useDeliveryQuote`. */
export type CheckoutFields = Omit<CheckoutForm, 'deliveryQuoteId'>;

const INITIAL: CheckoutFields = {
  name: '',
  phone: '',
  fulfillmentType: 'PICKUP',
  address: EMPTY_ADDRESS,
  paymentMethod: null,
  changeFor: '',
  notes: '',
  website: '',
};

/** Campos do formulário com outro nome no corpo da API (a chave dos erros). */
const ERROR_KEYS: Partial<Record<keyof CheckoutFields, string>> = {
  name: 'customerName',
  phone: 'customerPhone',
  paymentMethod: 'expectedPaymentMethod',
};

export function useCheckoutForm(store: PublicStore) {
  const { slug, deliveryAvailable, pickupAvailable } = store;
  const [form, setForm] = useState<CheckoutFields>(INITIAL);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [remember, setRemember] = useState(true);

  // Dados lembrados neste aparelho (ADR-0052 item 6).
  useEffect(() => {
    const saved = loadCustomer(slug);
    if (saved) {
      setForm((f) => ({
        ...f,
        name: saved.name,
        phone: maskPhone(saved.phone),
        address: saved.address ? { ...EMPTY_ADDRESS, ...saved.address } : EMPTY_ADDRESS,
        paymentMethod: saved.paymentMethod,
      }));
    }
  }, [slug]);

  // A entrega saiu do ar enquanto o cliente montava o pedido: volta para retirada.
  useEffect(() => {
    if (!deliveryAvailable && form.fulfillmentType === 'DELIVERY' && pickupAvailable) {
      setForm((f) => ({ ...f, fulfillmentType: 'PICKUP' }));
    }
  }, [deliveryAvailable, pickupAvailable, form.fulfillmentType]);

  const mergeErrors = (changes: FieldErrors) => setErrors((e) => ({ ...e, ...changes }));

  return {
    form,
    errors,
    setErrors,
    mergeErrors,
    remember,
    setRemember,
    setField<K extends keyof CheckoutFields>(key: K, value: CheckoutFields[K]) {
      setForm((f) => ({ ...f, [key]: value }));
      mergeErrors({ [ERROR_KEYS[key] ?? key]: undefined });
    },
    setAddress(changes: Partial<DeliveryAddressInput>) {
      setForm((f) => ({ ...f, address: { ...f.address, ...changes } }));
      const cleared = Object.fromEntries(Object.keys(changes).map((key) => [`deliveryAddress.${key}`, undefined]));
      mergeErrors({ ...cleared, deliveryQuoteId: undefined });
    },
  };
}

export type CheckoutFormState = ReturnType<typeof useCheckoutForm>;
