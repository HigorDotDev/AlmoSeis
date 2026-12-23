/**
 * Foto de item do cardápio com moldura (ADR-0064): sem foto, a moldura ocupa o mesmo espaço, para a lista ficar
 * alinhada. Para quem pode cadastrar, ela convida a pôr a foto.
 */
import { Ionicons } from '@expo/vector-icons';
import { Image } from 'expo-image';
import { Pressable, View } from 'react-native';

import { Text } from './primitives';
import { radius, space, useColors } from './theme';

export type ItemPhotoKind = 'dish' | 'side' | 'beverage' | 'addon' | 'combo';

const ICONS: Record<ItemPhotoKind, keyof typeof Ionicons.glyphMap> = {
  dish: 'fast-food-outline',
  side: 'restaurant-outline',
  beverage: 'pint-outline',
  addon: 'nutrition-outline',
  combo: 'pricetags-outline',
};

/** Miniatura das listas. `invite` mostra a câmera na moldura; o toque é o do cartão, que abre o cadastro. */
export function ItemThumb({ imageUrl, kind, invite = false, size = 56 }: { imageUrl: string | null; kind: ItemPhotoKind; invite?: boolean; size?: number }) {
  const c = useColors();
  const shape = { width: size, height: size, borderRadius: radius.sm };
  if (imageUrl) return <Image source={imageUrl} style={shape} contentFit="cover" cachePolicy="disk" />;
  return (
    <View
      testID="item-thumb-empty"
      accessibilityElementsHidden
      importantForAccessibility="no-hide-descendants"
      style={[shape, { alignItems: 'center', justifyContent: 'center', borderWidth: 1, borderStyle: invite ? 'dashed' : 'solid', borderColor: c.border, backgroundColor: c.surfaceAlt }]}
    >
      <Ionicons name={ICONS[kind]} size={size * 0.45} color={c.textMuted} />
      {invite ? (
        <View style={{ position: 'absolute', right: -4, bottom: -4, width: 22, height: 22, borderRadius: 11, alignItems: 'center', justifyContent: 'center', backgroundColor: c.primary }}>
          <Ionicons name="camera" size={13} color={c.primaryText} />
        </View>
      ) : null}
    </View>
  );
}

/** Foto grande do cadastro. Sem foto e com `onAdd`, a moldura inteira é o botão que abre a galeria. */
export function ItemPhotoFrame({ imageUrl, kind, onAdd, busy = false }: { imageUrl: string | null; kind: ItemPhotoKind; onAdd?: () => void; busy?: boolean }) {
  const c = useColors();
  const shape = { width: '100%', aspectRatio: 4 / 3, borderRadius: radius.md } as const;
  if (imageUrl) return <Image source={imageUrl} style={shape} contentFit="cover" cachePolicy="disk" />;
  const frame = [shape, { alignItems: 'center', justifyContent: 'center', gap: space.sm, padding: space.lg, borderWidth: 2, borderStyle: onAdd ? 'dashed' : 'solid', borderColor: c.border, backgroundColor: c.surfaceAlt } as const];
  if (!onAdd) {
    return (
      <View style={frame}>
        <Ionicons name={ICONS[kind]} size={48} color={c.textMuted} />
        <Text muted>Sem foto</Text>
      </View>
    );
  }
  return (
    <Pressable onPress={onAdd} disabled={busy} accessibilityRole="button" accessibilityLabel="Adicionar foto" accessibilityState={{ disabled: busy, busy }} style={({ pressed }) => [frame, { opacity: pressed || busy ? 0.7 : 1 }]}>
      <Ionicons name="camera-outline" size={48} color={c.primary} />
      <Text style={{ fontWeight: '700' }}>Adicionar foto</Text>
      <Text variant="small" muted style={{ textAlign: 'center' }}>
        Mostre como é: a foto aparece para o cliente na página de pedidos.
      </Text>
    </Pressable>
  );
}
