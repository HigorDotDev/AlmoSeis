import { Image } from 'react-native';

import { useColorMode } from './theme';

const sources = {
  light: require('../../../assets/brand/logo-light.png'),
  dark: require('../../../assets/brand/logo-dark.png'),
};

/** Proporção da arte (docs/brand/logo-light.svg). */
const RATIO = 4419 / 938;

/** Logomarca do Deliverei (ADR-0061): símbolo + nome, na versão do tema em uso. */
export function Logo({ width = 240 }: { width?: number }) {
  const mode = useColorMode();
  return (
    <Image
      source={sources[mode]}
      style={{ width, height: width / RATIO }}
      resizeMode="contain"
      accessibilityRole="image"
      accessibilityLabel="Deliverei"
    />
  );
}
