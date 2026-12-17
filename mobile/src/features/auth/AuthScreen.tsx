import type { ReactNode } from 'react';

import { Screen } from '@/components/ui';

/**
 * Telas sem sessão (login, cadastro, convite, senha): coluna estreita no meio da tela, igual no celular, no tablet e no
 * navegador. `centered` (login) centraliza também na vertical.
 */
export function AuthScreen({ children, centered }: { children: ReactNode; centered?: boolean }) {
  return (
    <Screen
      style={[
        { width: '100%', maxWidth: 440, alignSelf: 'center', paddingTop: 48 },
        centered && { flexGrow: 1, justifyContent: 'center', paddingBottom: 48 },
      ]}
    >
      {children}
    </Screen>
  );
}
