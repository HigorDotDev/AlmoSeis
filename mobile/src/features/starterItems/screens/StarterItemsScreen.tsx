/**
 * `menu/starter-items` — "Monte seu cardápio" (ADR-0064; 06 §6.5 "Itens prontos").
 * Dois passos: tocar nos itens e preencher os preços numa lista só. Logo depois de criar a conta (`useStarterPrompt`),
 * tem "Pular por agora". A gravação é [I]: tudo ou nada, com a mesma chave no reenvio (08 §8.5).
 */
import { Ionicons } from '@expo/vector-icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { router, Stack } from 'expo-router';
import { useState } from 'react';
import { Pressable, View } from 'react-native';

import { apiRequest } from '@/api/client';
import { critical } from '@/api/critical';
import { errorMessage } from '@/api/errors';
import { qk } from '@/api/queryKeys';
import type { ImportStarterItemsBody, StarterImport, StarterItem, StarterItems, StarterSection } from '@/api/types';
import { Banner, Button, Card, Chip, EmptyState, ErrorState, ItemThumb, MoneyInput, Row, Screen, Section, Skeleton, Text, radius, space, useColors } from '@/components/ui';
import { ToggleRow } from '@/features/fixedMenu/components';
import { invalidateForPath } from '@/features/sync/operations';
import { useCriticalMutation } from '@/features/sync/useCriticalMutation';
import { formatBRL, toCents } from '@/lib/money';
import { useCanWrite } from '@/stores/session';
import { useStarterPrompt } from '@/stores/starterPrompt';
import { toast } from '@/stores/toast';

import {
  asksPrice,
  asksSiteSale,
  hasHiddenItems,
  importBody,
  importedText,
  MAX_ITEMS,
  PHOTO_KINDS,
  pickedSections,
  priceErrors,
  serverPriceErrors,
  visibleSections,
  type Prices,
} from '../starterItems';

export default function StarterItemsScreen() {
  // Fixo enquanto a tela está aberta: sair limpa a marca.
  const [first] = useState(() => useStarterPrompt.getState().pending);
  const canManage = useCanWrite('catalog.manage');
  const client = useQueryClient();
  // Sempre relido ao abrir: o que já está no cardápio muda em outras telas.
  const bank = useQuery({ queryKey: qk.starterItems, queryFn: async () => (await apiRequest<StarterItems>('GET', '/starter-items')).data, enabled: canManage, staleTime: 0 });
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  const [prices, setPrices] = useState<Prices>({});
  const [showAll, setShowAll] = useState(false);
  const [onSite, setOnSite] = useState(false);
  const [step, setStep] = useState<'choose' | 'prices'>('choose');
  const [tried, setTried] = useState(false);
  const [unlinked, setUnlinked] = useState<string[] | null>(null);

  const leave = () => {
    useStarterPrompt.getState().setPending(false);
    if (first || !router.canGoBack()) router.replace('/');
    else router.back();
  };
  const sections = bank.data?.sections ?? [];
  const picked = pickedSections(sections, selected);
  const count = picked.reduce((n, s) => n + s.items.length, 0);
  const needsPrices = picked.some(asksPrice) || asksSiteSale(picked);

  const send = useCriticalMutation<ImportStarterItemsBody, StarterImport>({
    request: (body) => critical.importStarterItems(body),
    describe: (body) => `Adicionar ${body.items.length} itens prontos ao cardápio`,
    onConfirmed: (result) => {
      invalidateForPath(client, '/starter-items/import');
      toast(importedText(result.created), 'success');
      if (result.unlinkedAddonGroups.length > 0) setUnlinked(result.unlinkedAddonGroups);
      else leave();
    },
    onResolvedCompleted: leave,
  });

  const toggle = (codes: string[], on: boolean) =>
    setSelected((current) => {
      const next = new Set(current);
      for (const code of codes) {
        if (on) next.add(code);
        else next.delete(code);
      }
      return next;
    });

  const local = priceErrors(picked, prices);
  const fromServer = serverPriceErrors(picked, send.fieldErrors);
  const errorOf = (key: string) => (tried ? local[key] : undefined) ?? fromServer[key];

  const submit = () => {
    setTried(true);
    if (Object.keys(local).length > 0) return;
    void send.run(importBody(picked, prices, onSite && asksSiteSale(picked)));
  };

  const title = first ? 'Monte seu cardápio' : 'Itens prontos';
  const header = <Stack.Screen options={{ title }} />;
  const skip = first ? <Button title="Pular por agora" variant="ghost" onPress={leave} disabled={send.busy} /> : null;

  if (!canManage) {
    return (
      <Screen>
        {header}
        <Banner tone="info" text="Só o proprietário ou o gerente adicionam itens ao cardápio." />
        {skip}
      </Screen>
    );
  }

  if (unlinked) {
    return (
      <Screen key="done">
        {header}
        <Text variant="subtitle">Itens adicionados</Text>
        <Banner
          tone="warning"
          text={`Falta dizer em que pratos ${unlinked.length === 1 ? 'vale o grupo' : 'valem os grupos'} ${unlinked.map((g) => `“${g}”`).join(', ')}. Até lá, esses adicionais não aparecem no pedido.`}
        />
        <Text muted>No cardápio, abra o grupo em “Grupos de adicionais” e escolha as categorias ou os pratos em “Vale para”.</Text>
        <Button
          title={first ? 'Abrir o cardápio' : 'Voltar ao cardápio'}
          onPress={() => {
            leave();
            if (first) router.push('/menu/fixed-menu');
          }}
        />
        {first ? <Button title="Depois eu faço" variant="ghost" onPress={leave} /> : null}
      </Screen>
    );
  }

  if (step === 'prices') {
    return (
      // `key`: cada passo começa no topo, não na rolagem do anterior.
      <Screen key="prices">
        {header}
        <Text variant="subtitle">Preços</Text>
        <Text muted>Digite o seu preço de cada item. Dá para mudar depois no cadastro.</Text>
        {picked.map((s) => (
          <PriceSection key={s.code} section={s} prices={prices} disabled={send.busy} errorOf={errorOf} onChange={(key, price) => setPrices((p) => ({ ...p, [key]: price }))} />
        ))}
        {asksSiteSale(picked) ? (
          <Card>
            <ToggleRow label="Vender as bebidas também no site" hint="Pelo mesmo preço do balcão. Dá para mudar em cada tamanho depois." value={onSite} disabled={send.busy} onChange={setOnSite} />
          </Card>
        ) : null}
        {tried && Object.keys(local).length > 0 ? <Banner tone="danger" text="Falta o preço de alguns itens." /> : null}
        <SendState send={send} />
        <Button title={`Adicionar ${count} ${count === 1 ? 'item' : 'itens'}`} size="large" loading={send.state === 'sending'} disabled={send.busy || count === 0} onPress={submit} />
        <Button title="Voltar para a escolha" variant="ghost" disabled={send.busy} onPress={() => setStep('choose')} />
      </Screen>
    );
  }

  return (
    <Screen key="choose">
      {header}
      <Text muted>
        {first ? 'Sua conta está pronta. Toque no que você vende para começar com o cardápio adiantado.' : 'Toque no que você vende.'} Cada item vira uma cópia sua: nome, preço e foto mudam à vontade.
      </Text>
      {bank.isLoading ? <Skeleton lines={6} /> : null}
      {bank.isError && !bank.data ? <ErrorState message={errorMessage(bank.error)} onRetry={() => void bank.refetch()} /> : null}
      {bank.data && sections.length === 0 ? <EmptyState title="Nenhum item pronto para este tipo de estabelecimento" /> : null}
      {visibleSections(sections, showAll, selected).map((s) => (
        <ChooseSection key={s.code} section={s} selected={selected} disabled={send.busy} onToggle={toggle} />
      ))}
      {hasHiddenItems(sections) ? (
        <Button title={showAll ? 'Mostrar só as sugestões' : 'Ver itens de outros tipos'} variant="ghost" onPress={() => setShowAll((v) => !v)} />
      ) : null}
      {count > MAX_ITEMS ? <Banner tone="danger" text={`No máximo ${MAX_ITEMS} itens por vez.`} /> : null}
      <SendState send={send} />
      {bank.data ? (
        <Button
          title={count === 0 ? 'Escolha os itens' : needsPrices ? `Continuar com ${count} ${count === 1 ? 'item' : 'itens'}` : `Adicionar ${count} ${count === 1 ? 'item' : 'itens'}`}
          size="large"
          loading={send.state === 'sending'}
          disabled={count === 0 || count > MAX_ITEMS || send.busy}
          onPress={() => {
            setTried(false);
            if (needsPrices) setStep('prices');
            else submit();
          }}
        />
      ) : null}
      {skip}
    </Screen>
  );
}

function SendState({ send }: { send: { state: string; error: string | null } }) {
  if (send.error) return <Banner tone="danger" text={send.error} />;
  if (send.state === 'unknown') return <Banner tone="warning" text="Sem resposta do servidor. Confirmando se os itens entraram…" />;
  return null;
}

function ChooseSection({ section, selected, disabled, onToggle }: { section: StarterSection; selected: ReadonlySet<string>; disabled: boolean; onToggle: (codes: string[], on: boolean) => void }) {
  const open = section.items.filter((i) => !i.isAdded);
  const all = open.length > 0 && open.every((i) => selected.has(i.code));
  return (
    <Section
      title={section.title}
      right={
        open.length > 1 ? (
          <Button
            title={all ? 'Desmarcar' : 'Marcar todos'}
            accessibilityLabel={`${all ? 'Desmarcar todos' : 'Marcar todos'}: ${section.title}`}
            variant="ghost"
            disabled={disabled}
            onPress={() => onToggle(open.map((i) => i.code), !all)}
          />
        ) : null
      }
    >
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: space.sm }}>
        {section.items.map((i) => (
          <StarterTile key={i.code} item={i} section={section} selected={selected.has(i.code)} disabled={disabled} onPress={() => onToggle([i.code], !selected.has(i.code))} />
        ))}
      </View>
    </Section>
  );
}

function StarterTile({ item, section, selected, disabled, onPress }: { item: StarterItem; section: StarterSection; selected: boolean; disabled: boolean; onPress: () => void }) {
  const c = useColors();
  const on = selected || item.isAdded;
  const off = disabled || item.isAdded;
  return (
    <Pressable
      onPress={off ? undefined : onPress}
      disabled={off}
      accessibilityRole="checkbox"
      accessibilityState={{ checked: on, disabled: off }}
      accessibilityLabel={`${item.name}, ${section.title}${item.isAdded ? ', já no cardápio' : ''}`}
      style={({ pressed }) => ({
        width: 104,
        padding: space.sm,
        gap: space.xs,
        alignItems: 'center',
        justifyContent: 'center',
        minHeight: 72,
        borderRadius: radius.md,
        borderWidth: 2,
        borderColor: selected ? c.primary : c.border,
        backgroundColor: selected ? c.primaryBg : c.surface,
        opacity: item.isAdded ? 0.55 : pressed ? 0.7 : 1,
      })}
    >
      {/* Categoria não tem foto: sem moldura, que sugeriria uma. */}
      {section.kind === 'CATEGORY' ? null : <ItemThumb imageUrl={item.imageUrl} kind={PHOTO_KINDS[section.kind]} />}
      <Text variant="small" numberOfLines={2} style={{ textAlign: 'center', fontWeight: selected ? '700' : '400' }}>
        {item.name}
      </Text>
      {item.isAdded ? (
        <Text variant="small" muted>
          No cardápio
        </Text>
      ) : null}
      {/* Marcado também por ícone, não só por cor (RNF-001). */}
      {on ? <Ionicons name="checkmark-circle" size={22} color={selected ? c.primary : c.textMuted} style={{ position: 'absolute', top: 4, right: 4 }} /> : null}
    </Pressable>
  );
}

function PriceSection({
  section,
  prices,
  disabled,
  errorOf,
  onChange,
}: {
  section: StarterSection;
  prices: Prices;
  disabled: boolean;
  errorOf: (key: string) => string | undefined;
  onChange: (key: string, price: string) => void;
}) {
  const names = section.items.map((i) => i.name).join(', ');
  return (
    <Section title={section.title}>
      <Card>
        {!asksPrice(section) || section.priceScope === 'SECTION' ? <Text>{names}</Text> : null}
        {section.currentPrice !== null ? <Text muted>Usa o preço que já está no cardápio: {formatBRL(section.currentPrice)}.</Text> : null}
        {!asksPrice(section) ? null : section.priceScope === 'SECTION' ? (
          <MoneyInput label={`Preço: ${section.title}`} value={prices[section.code] ?? null} allowZero={false} editable={!disabled} onChange={(p) => onChange(section.code, p)} error={errorOf(section.code)} />
        ) : (
          section.items.map((i) => {
            const price = prices[i.code];
            const free = section.kind === 'ADDON' && price !== undefined && toCents(price) === 0;
            return (
              <View key={i.code} style={{ gap: space.xs }}>
                <Row style={{ alignItems: 'flex-end' }}>
                  <View style={{ flex: 1 }}>
                    <MoneyInput
                      label={section.priceRule === 'OPTIONAL' ? `${i.name} (opcional)` : i.name}
                      value={price ?? null}
                      allowZero={free}
                      editable={!disabled}
                      onChange={(p) => onChange(i.code, p)}
                      error={errorOf(i.code)}
                    />
                  </View>
                  {section.kind === 'ADDON' ? <Chip label="Grátis" selected={free} disabled={disabled} onPress={() => onChange(i.code, '0.00')} /> : null}
                </Row>
              </View>
            );
          })
        )}
      </Card>
    </Section>
  );
}
