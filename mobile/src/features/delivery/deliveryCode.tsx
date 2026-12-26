/**
 * Código de entrega do pedido do site (ADR-0067 itens 9 e 10): os 6 números que o cliente vê no acompanhamento. Quem tem
 * `deliveries.skip-code` (gerente e proprietário) pode concluir sem ele, com motivo.
 */
import { useState } from 'react';
import { View } from 'react-native';

import type { DeliveryProof } from '@/api/critical';
import { Button, TextField, space } from '@/components/ui';
import { usePermission } from '@/stores/session';

export function useDeliveryCode() {
  const canSkip = usePermission('deliveries.skip-code');
  const [code, setCode] = useState('');
  const [reason, setReason] = useState('');
  const [skipping, setSkipping] = useState(false);
  const [error, setError] = useState<string | null>(null);
  return {
    canSkip,
    code,
    reason,
    skipping,
    error,
    setCode: (text: string) => {
      setCode(text.replace(/\D/g, '').slice(0, 6));
      setError(null);
    },
    setReason: (text: string) => {
      setReason(text);
      setError(null);
    },
    toggleSkip: () => {
      setSkipping(!skipping);
      setError(null);
    },
    /** O que vai no envio; `null` = falta preencher (e o campo mostra o erro). */
    proof: (): DeliveryProof | null => {
      if (skipping) {
        if (reason.trim().length >= 3) return { skipCodeReason: reason.trim() };
        setError('Escreva o motivo.');
        return null;
      }
      if (code.length === 6) return { deliveryCode: code };
      setError('Digite os 6 números que o cliente informar.');
      return null;
    },
  };
}

export function DeliveryCodeField({ input }: { input: ReturnType<typeof useDeliveryCode> }) {
  return (
    <View style={{ gap: space.sm }}>
      {input.skipping ? (
        <TextField label="Por que concluir sem o código?" value={input.reason} onChangeText={input.setReason} error={input.error} maxLength={200} multiline hint="Fica registrado no histórico, com o seu nome." />
      ) : (
        <TextField
          label="Código de entrega"
          value={input.code}
          onChangeText={input.setCode}
          error={input.error}
          keyboardType="number-pad"
          autoComplete="off"
          placeholder="000000"
          hint="O cliente vê o código na tela do pedido."
          testID="delivery-code"
          style={{ fontSize: 24, letterSpacing: 6, textAlign: 'center' }}
        />
      )}
      {input.canSkip ? <Button title={input.skipping ? 'Usar o código do cliente' : 'Concluir sem o código'} variant="ghost" onPress={input.toggleSkip} /> : null}
    </View>
  );
}
