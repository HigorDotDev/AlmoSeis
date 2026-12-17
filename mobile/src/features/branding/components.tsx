import { Image } from 'expo-image';
import { View } from 'react-native';

import { Text, useColorMode, useColors } from '@/components/ui';

/** Foto de perfil do estabelecimento; sem foto, a inicial do nome. */
export function StoreAvatar({ name, imageUrl, size }: { name: string; imageUrl: string | null | undefined; size: number }) {
  const c = useColors();
  const shape = { width: size, height: size, borderRadius: size / 2 };
  if (imageUrl) return <Image source={imageUrl} style={shape} contentFit="cover" cachePolicy="disk" accessibilityLabel={`Foto de ${name}`} />;
  return (
    <View style={[shape, { backgroundColor: c.primaryBg, alignItems: 'center', justifyContent: 'center' }]}>
      <Text style={{ fontWeight: '700', fontSize: size * 0.42, color: c.primary }}>{name.slice(0, 1).toUpperCase()}</Text>
    </View>
  );
}

/**
 * Logo no lugar do nome (cabeçalho do app). No tema escuro ela fica sobre uma placa clara: a arte costuma ser escura e
 * com fundo transparente.
 */
export function StoreLogo({ name, logoUrl, height = 36, width = 150 }: { name: string; logoUrl: string; height?: number; width?: number }) {
  const dark = useColorMode() === 'dark';
  return (
    <View style={{ maxWidth: width, width: '100%', height, borderRadius: 8, backgroundColor: dark ? '#FFFFFF' : 'transparent', paddingHorizontal: dark ? 6 : 0, paddingVertical: dark ? 3 : 0 }}>
      <Image source={logoUrl} style={{ flex: 1 }} contentFit="contain" contentPosition={dark ? 'center' : 'left'} cachePolicy="disk" accessibilityLabel={name} />
    </View>
  );
}
