'use client';

import { useEffect, useRef, useState } from 'react';
import { browserApi } from '@/lib/api/client';
import type { DeliveryAddressInput, ZipCodeAddress } from '@/lib/api/types';
import { maskZipCode, zipDigits } from '@/lib/delivery';

/** `empty`: CEP incompleto. `failed`: a consulta não respondeu, e o cliente digita o endereço. */
export type ZipCodeStatus = 'empty' | 'loading' | 'found' | 'notFound' | 'failed';

interface Lookup {
  digits: string;
  status: 'found' | 'notFound' | 'failed';
  address: ZipCodeAddress | null;
}

/** CEP → rua, bairro, cidade e UF (ADR-0066). Só preenche o CEP que o cliente digitou; o endereço lembrado não muda. */
export function useZipCode(slug: string, zipCode: string | null, onChange: (changes: Partial<DeliveryAddressInput>) => void) {
  const digits = zipDigits(zipCode);
  const [lookup, setLookup] = useState<Lookup | null>(null);
  const typed = useRef<string | null>(null);
  const lastComplete = useRef('');
  const fill = useRef(onChange);
  useEffect(() => {
    fill.current = onChange;
  });

  useEffect(() => {
    if (digits.length !== 8) return;
    lastComplete.current = digits;
    let active = true;
    void browserApi()
      .getZipCode(slug, digits)
      .then((result) => {
        if (!active) return;
        if (!result.ok) {
          const missing = result.kind === 'problem' && result.problem.errorCode === 'ZipCodeNotFound';
          setLookup({ digits, status: missing ? 'notFound' : 'failed', address: null });
          return;
        }
        const address = result.data;
        setLookup({ digits, status: 'found', address });
        if (typed.current !== digits) return;
        typed.current = null;
        fill.current({ street: address.street ?? '', neighborhood: address.neighborhood ?? '', city: address.city, state: address.state });
      });
    return () => {
      active = false;
    };
  }, [slug, digits]);

  const current = lookup?.digits === digits ? lookup : null;
  const status: ZipCodeStatus = digits.length !== 8 ? 'empty' : (current?.status ?? 'loading');

  return {
    status,
    address: current?.address ?? null,
    change(text: string) {
      const next = zipDigits(text);
      const changed = next.length === 8 && next !== lastComplete.current;
      if (changed) typed.current = next;
      // Rua e bairro do CEP anterior não servem para o novo.
      onChange({ zipCode: maskZipCode(text), ...(changed ? { street: '', neighborhood: '', city: null, state: null } : {}) });
    },
  };
}
