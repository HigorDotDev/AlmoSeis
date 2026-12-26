/**
 * Endereço pelo CEP (ADR-0066): o CEP vem primeiro, traz rua, bairro, cidade e UF já preenchidos e travados, e a
 * pessoa digita só número e complemento. O que o CEP não traz (CEP único da cidade) e tudo, quando a consulta falha,
 * fica aberto para digitar.
 */
import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef } from 'react';
import { View } from 'react-native';

import { zipCodesApi } from '@/api/endpoints/zipCodes';
import { errorMessage, isApiError } from '@/api/errors';
import { qk } from '@/api/queryKeys';
import { Row, TextField, space } from '@/components/ui';

import { maskZipCode, zipDigits } from './address';

type Part = 'zipCode' | 'street' | 'number' | 'complement' | 'neighborhood' | 'city' | 'state' | 'reference';
/** O que o CEP traz. */
const FROM_ZIP = ['street', 'neighborhood', 'city', 'state'] as const;

export type AddressValue = Partial<Record<Part, string | null>>;
export type AddressErrors = Partial<Record<Part, string | null | undefined>>;

interface Props {
  value: AddressValue;
  /** Só o que mudou. */
  onChange: (patch: Partial<Record<Part, string>>) => void;
  errors?: AddressErrors;
  editable?: boolean;
  /** Ponto de referência: só no endereço de cliente. */
  withReference?: boolean;
}

export function AddressFields({ value, onChange, errors, editable = true, withReference = true }: Props) {
  const digits = zipDigits(value.zipCode);
  const complete = digits.length === 8;
  const lookup = useQuery({
    queryKey: qk.zipCode(digits),
    queryFn: async () => (await zipCodesApi.get(digits)).data,
    enabled: complete && editable,
    staleTime: Infinity,
    retry: false,
  });
  const found = complete ? lookup.data : undefined;
  const notFound = complete && isApiError(lookup.error, 'ZipCodeNotFound');
  const failed = complete && lookup.isError && !notFound;
  const open = editable && (!!found || failed);

  // Só preenche o CEP que a pessoa acabou de digitar: abrir um endereço salvo não muda nada.
  const typed = useRef<string | null>(null);
  const lastComplete = useRef(digits);
  useEffect(() => {
    if (complete) lastComplete.current = digits;
    if (!found || typed.current !== digits) return;
    typed.current = null;
    onChange(Object.fromEntries(FROM_ZIP.filter((k) => found[k]).map((k) => [k, found[k]!])));
  }, [complete, digits, found, onChange]);

  const changeZip = (text: string) => {
    const next = zipDigits(text);
    const changed = next.length === 8 && next !== lastComplete.current;
    if (changed) typed.current = next;
    // Rua e bairro do CEP anterior não servem para o novo.
    onChange({ zipCode: maskZipCode(text), ...(changed ? { street: '', neighborhood: '', city: '', state: '' } : {}) });
  };

  const field = (part: Part, label: string, maxLength: number) => {
    const locked = (FROM_ZIP as readonly string[]).includes(part) && !!found?.[part as (typeof FROM_ZIP)[number]] && !!value[part];
    return (
      <TextField
        label={label}
        value={value[part] ?? ''}
        onChangeText={(t) => onChange({ [part]: part === 'state' ? t.replace(/[^A-Za-z]/g, '').toUpperCase() : t })}
        editable={open && !locked}
        maxLength={maxLength}
        autoCapitalize={part === 'state' ? 'characters' : 'sentences'}
        error={errors?.[part]}
      />
    );
  };

  return (
    <View style={{ gap: space.sm }}>
      <TextField
        label="CEP"
        value={maskZipCode(value.zipCode ?? '')}
        onChangeText={changeZip}
        editable={editable}
        keyboardType="number-pad"
        placeholder="00000-000"
        error={notFound ? errorMessage(lookup.error) : errors?.zipCode}
        hint={
          failed
            ? 'Não conseguimos consultar o CEP agora. Preencha o endereço.'
            : complete && lookup.isLoading
              ? 'Buscando o endereço…'
              : editable && !complete
                ? 'Digite o CEP para preencher o endereço.'
                : undefined
        }
      />
      {field('street', 'Rua', 120)}
      <Row style={{ alignItems: 'flex-start' }}>
        <View style={{ flex: 1 }}>{field('number', 'Número', 10)}</View>
        <View style={{ flex: 2 }}>{field('complement', 'Complemento (opcional)', 60)}</View>
      </Row>
      {field('neighborhood', 'Bairro', 60)}
      <Row style={{ alignItems: 'flex-start' }}>
        <View style={{ flex: 3 }}>{field('city', 'Cidade', 80)}</View>
        <View style={{ flex: 1 }}>{field('state', 'UF', 2)}</View>
      </Row>
      {withReference ? field('reference', 'Referência (opcional)', 120) : null}
    </View>
  );
}
