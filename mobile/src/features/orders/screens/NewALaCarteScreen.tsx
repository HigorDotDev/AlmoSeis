import { Stack } from 'expo-router';
import { useMemo, useState } from 'react';
import { KeyboardAvoidingView, Platform, View } from 'react-native';

import { errorMessage } from '@/api/errors';
import { Banner, ConfirmDialog, ErrorState, Row, Screen, Section, Skeleton, Text, TextField, space } from '@/components/ui';
import { EMPTY_MENU } from '@/features/fixedMenu/fixedMenu';
import { useFixedMenu } from '@/features/fixedMenu/hooks';
import { formatBRL } from '@/lib/money';

import { aLaCarteFormIssue, buildALaCarteBody, confirmLines, emptyALaCarteForm, fixedMenuBook, previewALaCarteCents, type ALaCarteForm, type ALaCarteLine } from '../aLaCarte';
import { ALaCarteLineCard, ALaCarteLineSheet, FixedMenuPicker, lineEditable } from '../aLaCarteComponents';
import { DraftOffer, SubmitFooter } from '../formParts';
import { useOrderDraftForm, useOrderSubmit } from '../useOrderDraftForm';

/**
 * 08 §8.9 `orders/new/a-la-carte`: abrir comanda à la carte no salão (ADR-0058 item 5), no fluxo do PF: mesa e/ou
 * comanda, itens só do cardápio fixo (preço de balcão), "Abrir comanda" → Confirma → `POST /orders` [I].
 */
export default function NewALaCarteScreen() {
  // Leitura de venda: sem os inativos; pausados vêm com `isSellable: false` e aparecem desabilitados.
  const fixedMenu = useFixedMenu(false);
  const draftForm = useOrderDraftForm<ALaCarteForm>('NEW_ORDER_A_LA_CARTE', emptyALaCarteForm);
  const { v, set, offer } = draftForm;
  const [sheet, setSheet] = useState<{ line: ALaCarteLine; editing: boolean } | null>(null);
  const [issue, setIssue] = useState<string | null>(null);

  const book = useMemo(() => fixedMenuBook(fixedMenu.data ?? EMPTY_MENU), [fixedMenu.data]);
  const preview = previewALaCarteCents(v, book);
  const { askConfirm, footer, dialog } = useOrderSubmit(draftForm, preview, (f) => buildALaCarteBody(f, book));

  const putLine = (line: ALaCarteLine) => set('lines', v.lines.some((l) => l.key === line.key) ? v.lines.map((l) => (l.key === line.key ? line : l)) : [...v.lines, line]);

  const review = () => {
    const problem = aLaCarteFormIssue(v, book);
    setIssue(problem);
    if (!problem) askConfirm();
  };

  return (
    <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
      <Stack.Screen options={{ title: 'Abrir comanda' }} />
      <Screen>
        <DraftOffer {...offer} />
        <Row>
          <View style={{ flex: 1 }}>
            <TextField label="Mesa" value={v.tableLabel} onChangeText={(t) => set('tableLabel', t)} keyboardType="number-pad" />
          </View>
          <View style={{ flex: 1 }}>
            <TextField label="Comanda" value={v.tabNumber} onChangeText={(t) => set('tabNumber', t)} keyboardType="number-pad" />
          </View>
        </Row>
        <TextField label="Nome do cliente (opcional)" value={v.customerName} onChangeText={(t) => set('customerName', t)} />

        {v.lines.length ? (
          <Section title="Na comanda">
            {v.lines.map((l) => (
              <ALaCarteLineCard
                key={l.key}
                line={l}
                book={book}
                onChange={putLine}
                onEdit={lineEditable(l, book) ? () => setSheet({ line: l, editing: true }) : undefined}
                onRemove={() => set('lines', v.lines.filter((x) => x.key !== l.key))}
              />
            ))}
          </Section>
        ) : null}

        {fixedMenu.isLoading ? <Skeleton lines={4} /> : null}
        {fixedMenu.isError ? <ErrorState message={errorMessage(fixedMenu.error)} onRetry={() => void fixedMenu.refetch()} /> : null}
        {fixedMenu.data ? <FixedMenuPicker book={book} onPick={(line) => setSheet({ line, editing: false })} onAddDirect={putLine} /> : null}

        <View style={{ gap: space.sm }}>
          <TextField label="Observações da comanda" value={v.notes} onChangeText={(n) => set('notes', n)} multiline />
          {issue ? <Banner tone="danger" text={issue} /> : null}
        </View>
      </Screen>

      <SubmitFooter {...footer} label="Abrir comanda" onPress={review} />

      {sheet ? <ALaCarteLineSheet key={sheet.line.key} initial={sheet.line} editing={sheet.editing} book={book} onSave={putLine} onClose={() => setSheet(null)} /> : null}

      <ConfirmDialog
        title="Abrir comanda?"
        lines={[
          { label: 'Mesa / comanda', value: [v.tableLabel && `Mesa ${v.tableLabel}`, v.tabNumber && `Comanda ${v.tabNumber}`].filter(Boolean).join(' · ') },
          ...(v.customerName.trim() ? [{ label: 'Cliente', value: v.customerName.trim() }] : []),
          ...confirmLines(book, v.lines),
          { label: 'Prévia do total', value: formatBRL(preview) },
        ]}
        confirmLabel={`Abrir comanda · ${formatBRL(preview)}`}
        {...dialog}
      >
        <Text variant="small" muted>
          Preço de balcão. O total oficial vem do servidor.
        </Text>
      </ConfirmDialog>
    </KeyboardAvoidingView>
  );
}
