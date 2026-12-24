/**
 * "Monte seu cardápio" logo depois de criar a conta (ADR-0064 item 3). Só em memória: fechar o app conta como pular, e
 * a tela continua no cardápio. Quem lê é a entrada (`app/index.tsx`), porque ao entrar o layout de autenticação já
 * redireciona para lá e desmonta a tela de cadastro.
 */
import { create } from 'zustand';

interface StarterPromptState {
  pending: boolean;
  setPending: (pending: boolean) => void;
}

export const useStarterPrompt = create<StarterPromptState>((set) => ({ pending: false, setPending: (pending) => set({ pending }) }));
