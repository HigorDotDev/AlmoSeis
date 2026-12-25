import { router, Stack } from 'expo-router';
import { useMemo, useState } from 'react';
import { KeyboardAvoidingView, Platform, View } from 'react-native';

import { Banner, Button, Card, ConfirmDialog, IconButton, Row, Screen, Section, Text, TextField, WeightInput } from '@/components/ui';
import { useProducts } from '@/features/catalog/hooks';
import { useSettings } from '@/features/session/hooks';
import { formatBRL } from '@/lib/money';
import { gramsToKgLabel, previewKiloAmountCents } from '@/lib/weight';
import { usePermission } from '@/stores/session';

import { beverageLines, buildKiloBody, emptyKiloForm, previewKiloCents, priceBook, type KiloForm } from '../compose';
import { BeverageGrid, DraftOffer, SubmitFooter } from '../formParts';
import { firstIssue, kiloFormSchema } from '../schemas';
import { useOrderDraftForm, useOrderSubmit } from '../useOrderDraftForm';

/** 08 §8.9 `orders/new/kilo`: mesa e comanda, pesagens em kg → gramas, prévia pelo preço/kg. */
export default function NewKiloScreen() {
  const canPricing = usePermission('settings.manage');
  const products = useProducts();
  const settings = useSettings();
  const draftForm = useOrderDraftForm<KiloForm>('NEW_ORDER_KILO', emptyKiloForm);
  const { v, set, offer } = draftForm;
  const [grams, setGrams] = useState<number | null>(null);
  const [inputKey, setInputKey] = useState(0);
  const [issue, setIssue] = useState<string | null>(null);

  const pricePerKg = settings.data?.kiloPricePerKg ?? null;
  const book = useMemo(() => priceBook([], products.data), [products.data]);
  const preview = previewKiloCents(v, book, pricePerKg);
  const beverages = (products.data ?? []).filter((p) => p.kind === 'BEVERAGE' && p.isActive && p.isAvailable);
  const { askConfirm, footer, dialog } = useOrderSubmit(draftForm, preview, buildKiloBody);


  const addWeighing = () => {
    if (grams === null) return;
    set('weighings', [...v.weighings, grams]);
    setGrams(null);
    setInputKey((k) => k + 1);
  };

  const review = () => {
    const parsed = kiloFormSchema.safeParse(v);
    setIssue(firstIssue(parsed));
    if (parsed.success) askConfirm();
  };

  return (
    <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
      <Stack.Screen options={{ title: 'Nova comanda (quilo)' }} />
      <Screen>
        <DraftOffer {...offer} />
        {!pricePerKg && settings.isSuccess ? (
          <Banner tone="warning" text="Configure o preço do quilo antes de registrar pesagens." action={canPricing ? { label: 'Configurar preços', onPress: () => router.push('/menu/pricing') } : undefined} />
        ) : null}
        <Row>
          <View style={{ flex: 1 }}>
            <TextField label="Mesa" value={v.tableLabel} onChangeText={(t) => set('tableLabel', t)} keyboardType="number-pad" />
          </View>
          <View style={{ flex: 1 }}>
            <TextField label="Comanda" value={v.tabNumber} onChangeText={(t) => set('tabNumber', t)} keyboardType="number-pad" />
          </View>
        </Row>

        <Section title={`Pesagens${pricePerKg ? ` · ${formatBRL(pricePerKg)}/kg` : ''}`}>
          <WeightInput key={inputKey} label="Peso no prato" onChange={setGrams} />
          <Button title="Adicionar pesagem" icon="add" variant="secondary" disabled={grams === null || !pricePerKg} onPress={addWeighing} />
          {v.weighings.map((g, i) => (
            <Card key={`${g}-${i}`}>
              <Row style={{ justifyContent: 'space-between' }}>
                <Text>{gramsToKgLabel(g)}</Text>
                <Text>{pricePerKg ? formatBRL(previewKiloAmountCents(g, pricePerKg)) : '—'}</Text>
                <IconButton icon="trash-outline" label="Remover pesagem" onPress={() => set('weighings', v.weighings.filter((_, j) => j !== i))} />
              </Row>
            </Card>
          ))}
        </Section>

        <Section title="Bebidas (opcional)">
          <BeverageGrid beverages={beverages} value={v.beverages} onChange={(b) => set('beverages', b)} />
        </Section>
        {issue ? <Banner tone="danger" text={issue} /> : null}
      </Screen>

      <SubmitFooter {...footer} label="Registrar comanda" onPress={review} />

      <ConfirmDialog
        title="Registrar comanda?"
        lines={[
          { label: 'Mesa / comanda', value: [v.tableLabel && `Mesa ${v.tableLabel}`, v.tabNumber && `Comanda ${v.tabNumber}`].filter(Boolean).join(' · ') },
          ...v.weighings.map((g, i) => ({ label: `Pesagem ${i + 1}: ${gramsToKgLabel(g)}`, value: pricePerKg ? formatBRL(previewKiloAmountCents(g, pricePerKg)) : '—' })),
          ...beverageLines(book, v.beverages),
          { label: 'Prévia do total', value: formatBRL(preview) },
        ]}
        confirmLabel={`Registrar ${formatBRL(preview)}`}
        {...dialog}
      />
    </KeyboardAvoidingView>
  );
}
