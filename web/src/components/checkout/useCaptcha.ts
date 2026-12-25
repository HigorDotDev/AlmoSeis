'use client';

import { useRef, useState } from 'react';
import type { TurnstileHandle } from '../Turnstile';

export const TURNSTILE_SITE_KEY = process.env.NEXT_PUBLIC_TURNSTILE_SITE_KEY ?? '';
export const CAPTCHA_WAIT_TEXT = 'Aguarde a verificação anti-robô terminar.';

export interface Captcha {
  enabled: boolean;
  /** Ligada e ainda sem token: nada pode ser enviado. */
  waiting: boolean;
  /** O token é de uso único (ADR-0045 item 12): entrega o atual e já pede outro. */
  takeToken: () => string | null;
}

export function useCaptcha(enabled: boolean) {
  const [token, setToken] = useState<string | null>(null);
  const widget = useRef<TurnstileHandle>(null);
  const captcha: Captcha = {
    enabled,
    waiting: enabled && !token,
    takeToken() {
      if (!enabled) return null;
      widget.current?.reset();
      return token;
    },
  };
  return { captcha, widget, setToken };
}
