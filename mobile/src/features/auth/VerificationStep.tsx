import { useEffect, useState } from 'react';

import { errorMessage, isApiError } from '@/api/errors';
import type { SignupVerification } from '@/api/types';
import { Banner, Button, Text, TextField } from '@/components/ui';

import { useConfirmSignupCode, useResendSignupCode } from './hooks';

/** Segundos até `iso`, atualizados a cada segundo; 0 quando já passou. */
function useSecondsUntil(iso: string | null): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);
  return iso ? Math.max(0, Math.ceil((Date.parse(iso) - now) / 1000)) : 0;
}

/**
 * Código do cadastro (ADR-0062): primeiro o do e-mail, depois o do celular, se o servidor pedir. `onLost` = a verificação
 * venceu no servidor e os dados precisam ser conferidos de novo.
 */
export function VerificationStep({ verification, onChange, onLost }: { verification: SignupVerification; onChange: (v: SignupVerification) => void; onLost: () => void }) {
  const [code, setCode] = useState('');
  const confirm = useConfirmSignupCode();
  const resend = useResendSignupCode();
  const wait = useSecondsUntil(verification.resendAvailableAt);
  const byWhatsApp = verification.nextStep === 'WHATSAPP';

  const onError = (e: unknown) => {
    if (isApiError(e, 'SignupNotVerified')) onLost();
  };
  const send = (value: string) => {
    if (confirm.isPending) return;
    resend.reset();
    confirm.mutate(
      { verificationId: verification.verificationId, code: value },
      {
        onSuccess: (v) => {
          setCode('');
          onChange(v);
        },
        onError: (e) => {
          setCode('');
          onError(e);
        },
      },
    );
  };

  const error = confirm.error ?? resend.error;
  return (
    <>
      <Text>
        {byWhatsApp ? 'Enviamos um código pelo WhatsApp para ' : 'Enviamos um código para '}
        <Text style={{ fontWeight: '700' }}>{verification.destination}</Text>. {byWhatsApp ? '' : 'Se não aparecer, olhe a caixa de spam.'}
      </Text>
      {verification.delivered ? null : <Banner tone="warning" text="Não conseguimos enviar o código agora. Espere um instante e peça de novo." />}
      <TextField
        key={verification.nextStep}
        label="Código de 6 números"
        value={code}
        onChangeText={(t) => {
          const digits = t.replace(/\D/g, '').slice(0, 6);
          setCode(digits);
          if (digits.length === 6) send(digits);
        }}
        keyboardType="number-pad"
        autoComplete="one-time-code"
        textContentType="oneTimeCode"
        autoFocus
      />
      {error ? <Banner tone="danger" text={errorMessage(error)} /> : null}
      <Button title="Confirmar" onPress={() => send(code)} disabled={code.length !== 6} loading={confirm.isPending} />
      <Button
        title={wait > 0 ? `Reenviar código em ${wait} s` : verification.resendAvailableAt ? 'Reenviar código' : 'Não dá para reenviar mais'}
        variant="secondary"
        disabled={wait > 0 || !verification.resendAvailableAt}
        loading={resend.isPending}
        onPress={() => {
          confirm.reset();
          resend.mutate(verification.verificationId, { onSuccess: onChange, onError });
        }}
      />
    </>
  );
}
