import { create } from 'zustand';

export type ToastTone = 'success' | 'error' | 'info';

interface Toast {
  id: number;
  message: string;
  tone: ToastTone;
  /** Aviso da operação (pedido novo, pedido pronto): maior, fica mais tempo e o toque abre o pedido. */
  onPress?: () => void;
}

interface ToastState {
  toasts: Toast[];
  show(message: string, tone?: ToastTone, onPress?: () => void): void;
  dismiss(id: number): void;
}

const TOAST_MS = 3500;
const NOTICE_MS = 10_000;

let seq = 0;

export const useToast = create<ToastState>((set, get) => ({
  toasts: [],
  show(message, tone = 'success', onPress) {
    const id = ++seq;
    set({ toasts: [...get().toasts.slice(-2), { id, message, tone, onPress }] });
    setTimeout(() => get().dismiss(id), onPress ? NOTICE_MS : TOAST_MS);
  },
  dismiss: (id) => set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) })),
}));

export const toast = (message: string, tone?: ToastTone) => useToast.getState().show(message, tone);
export const notice = (message: string, onPress: () => void) => useToast.getState().show(message, 'info', onPress);
