/** O que as telas de pedido novo têm em comum: formulário com rascunho automático (RN-014.3) e o envio com confirmação. */
import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { useForm, useWatch, type DefaultValues, type FieldValues, type Path, type PathValue } from 'react-hook-form';

import type { CreateOrderBody } from '@/api/types';
import type { DraftKind } from '@/db/schema';
import { useDraft } from '@/features/drafts/useDraft';
import { useIsOnline } from '@/stores/connectivity';

import { useCreateOrder } from './hooks';

export function useOrderDraftForm<F extends FieldValues>(kind: DraftKind, empty: () => F) {
  const draft = useDraft<F>(kind);
  const form = useForm<F>({ defaultValues: empty() as DefaultValues<F> });
  const v = useWatch({ control: form.control }) as F;

  const { save } = draft;
  const { isDirty } = form.formState;
  useEffect(() => {
    if (isDirty) save(v);
  }, [v, save, isDirty]);

  const set = <K extends keyof F & string>(key: K, value: F[K]) => form.setValue(key as unknown as Path<F>, value as PathValue<F, Path<F>>, { shouldDirty: true });

  /** Props de `DraftOffer`. */
  const offer = {
    offer: draft.offer,
    onResume: () => {
      const value = draft.resume();
      // Campo criado depois do rascunho entra vazio.
      if (value) form.reset({ ...empty(), ...value });
    },
    onDiscard: () => void draft.discardOffer(),
  };

  return { form, v, set, draft, offer };
}

/** Confirma → `POST /orders` [I] → abre o pedido. Resultado desconhecido: o diálogo fica aberto enquanto verifica. */
export function useOrderSubmit<F extends FieldValues>(
  { v, draft }: Pick<ReturnType<typeof useOrderDraftForm<F>>, 'v' | 'draft'>,
  previewCents: number,
  buildBody: (form: F) => CreateOrderBody,
) {
  const online = useIsOnline();
  const [confirming, setConfirming] = useState(false);
  const create = useCreateOrder({ draftId: draft.draftId, previewCents, onCreated: (o) => router.replace(`/orders/${o.id}`) });

  const submit = async () => {
    const body = buildBody(v);
    await draft.flush(v);
    const outcome = await create.run(body);
    if (outcome.kind !== 'unknown' && outcome.kind !== 'ignored') setConfirming(false);
  };

  return {
    fieldErrors: create.fieldErrors,
    askConfirm: () => setConfirming(true),
    /** Props de `SubmitFooter`. */
    footer: { previewCents, online, loading: create.busy, unknown: create.state === 'unknown', error: create.error },
    /** Props de `ConfirmDialog`. */
    dialog: { visible: confirming, ...create.dialog, onCancel: () => setConfirming(false), onConfirm: () => void submit() },
  };
}
