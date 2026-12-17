/**
 * 08 §8.10 `menu/branding` — Personalização (ADR-0063): banner e foto de perfil da página de pedidos, e a logo do
 * cabeçalho do app. Cada imagem é gravada na hora, com `If-Match`; `settings.manage`.
 */
import { Image } from 'expo-image';
import * as ImagePicker from 'expo-image-picker';
import { router, Stack } from 'expo-router';
import type { ReactNode } from 'react';
import { View } from 'react-native';

import { errorMessage, isApiError } from '@/api/errors';
import type { Tenant, TenantImageKind } from '@/api/types';
import { Banner, Button, Card, ErrorState, Row, Screen, Skeleton, Text, radius, space, useColors } from '@/components/ui';
import { useTenant } from '@/features/session/hooks';
import { storefrontSections } from '@/features/tenant/establishment';
import { confirmAction } from '@/lib/confirm';
import { useCanWrite, useSession } from '@/stores/session';
import { toast } from '@/stores/toast';

import { StoreAvatar, StoreLogo } from './components';
import { useSetTenantImage } from './hooks';

const texts: Record<TenantImageKind, { title: string; about: string; hint: string; saved: string; removed: string }> = {
  BANNER: {
    title: 'Banner',
    about: 'Aparece no topo da sua página de pedidos.',
    hint: 'Use uma foto deitada, de pelo menos 1200 × 400. Cortamos no centro, na proporção 3 por 1.',
    saved: 'Banner atualizado',
    removed: 'Banner removido',
  },
  PROFILE: {
    title: 'Foto de perfil',
    about: 'Aparece ao lado do nome na página de pedidos e no app.',
    hint: 'Use uma imagem quadrada, de pelo menos 200 × 200. Ela é mostrada em círculo.',
    saved: 'Foto de perfil atualizada',
    removed: 'Foto de perfil removida',
  },
  LOGO: {
    title: 'Logo no app',
    about: 'Opcional. Aparece no lugar do nome, no cabeçalho do app.',
    hint: 'Prefira PNG com fundo transparente, mais largo do que alto.',
    saved: 'Logo atualizada',
    removed: 'Logo removida: o cabeçalho volta a mostrar o nome',
  },
};

export default function BrandingScreen() {
  const tenant = useTenant();
  const me = useSession((s) => s.me);
  if (tenant.isError && !tenant.data) {
    return (
      <Screen>
        <Stack.Screen options={{ title: 'Personalização' }} />
        <ErrorState message={errorMessage(tenant.error)} onRetry={() => void tenant.refetch()} />
      </Screen>
    );
  }
  if (!tenant.data) return <Skeleton lines={6} />;
  const t = tenant.data;
  const hasPage = storefrontSections(me).length > 0;
  return (
    <Screen>
      <Stack.Screen options={{ title: 'Personalização' }} />
      {hasPage ? (
        <ImageSection kind="BANNER" tenant={t} has={!!t.bannerUrl}>
          {t.bannerUrl ? (
            <Image source={t.bannerUrl} style={{ width: '100%', aspectRatio: 3, borderRadius: radius.md }} contentFit="cover" cachePolicy="disk" accessibilityLabel="Banner atual" />
          ) : (
            <Placeholder text="Sem banner" />
          )}
        </ImageSection>
      ) : null}
      <ImageSection kind="PROFILE" tenant={t} has={!!t.profileImageUrl}>
        <View style={{ alignItems: 'center' }}>
          <StoreAvatar name={t.name} imageUrl={t.profileImageUrl} size={112} />
        </View>
      </ImageSection>
      <ImageSection kind="LOGO" tenant={t} has={!!t.logoUrl}>
        {t.logoUrl ? <StoreLogo name={t.name} logoUrl={t.logoUrl} height={56} width={240} /> : <Text variant="subtitle">{t.name}</Text>}
      </ImageSection>
      {hasPage ? <Button title="Ir para a página de pedidos" variant="ghost" onPress={() => router.push('/menu/storefront')} /> : null}
    </Screen>
  );
}

function Placeholder({ text }: { text: string }) {
  const c = useColors();
  return (
    <View style={{ width: '100%', aspectRatio: 3, borderRadius: radius.md, borderWidth: 1, borderStyle: 'dashed', borderColor: c.border, backgroundColor: c.surfaceAlt, alignItems: 'center', justifyContent: 'center' }}>
      <Text muted>{text}</Text>
    </View>
  );
}

function ImageSection({ kind, tenant, has, children }: { kind: TenantImageKind; tenant: Tenant; has: boolean; children: ReactNode }) {
  const canEdit = useCanWrite('settings.manage');
  const save = useSetTenantImage();
  const text = texts[kind];
  const pick = async () => {
    save.reset();
    const result = await ImagePicker.launchImageLibraryAsync({ mediaTypes: ['images'], quality: 1 });
    const asset = result.canceled ? null : result.assets[0];
    if (asset) save.mutate({ kind, uri: asset.uri, version: tenant.version }, { onSuccess: () => toast(text.saved, 'success') });
  };
  return (
    <Card style={{ gap: space.md, padding: space.lg }}>
      <View>
        <Text variant="subtitle">{text.title}</Text>
        <Text variant="small" muted>
          {text.about}
        </Text>
      </View>
      {children}
      {canEdit ? (
        <>
          <Text variant="small" muted>
            {text.hint}
          </Text>
          <Row gap={space.md}>
            <Button title={has ? 'Alterar' : 'Enviar'} accessibilityHint={text.title} testID={`pick-${kind}`} icon="image-outline" variant="secondary" loading={save.isPending} onPress={() => void pick()} style={{ flex: 1 }} />
            {has ? (
              <Button
                title="Remover"
                accessibilityHint={text.title}
                testID={`remove-${kind}`}
                variant="ghost"
                disabled={save.isPending}
                onPress={() =>
                  confirmAction({
                    title: `Remover: ${text.title.toLowerCase()}?`,
                    confirmText: 'Remover',
                    onConfirm: () => save.mutate({ kind, uri: null, version: tenant.version }, { onSuccess: () => toast(text.removed, 'success') }),
                  })
                }
                style={{ flex: 1 }}
              />
            ) : null}
          </Row>
        </>
      ) : null}
      {save.error ? (
        <Banner
          tone={isApiError(save.error, 'VersionConflict') ? 'warning' : 'danger'}
          text={
            isApiError(save.error, 'VersionConflict')
              ? 'Os dados do estabelecimento mudaram enquanto você editava. Confira e tente de novo.'
              : isApiError(save.error)
                ? errorMessage(save.error)
                : 'Não conseguimos enviar a imagem. Confira a internet e tente de novo.'
          }
        />
      ) : null}
    </Card>
  );
}
