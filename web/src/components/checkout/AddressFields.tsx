import type { DeliveryAddressInput } from '@/lib/api/types';
import type { FieldErrors } from '@/lib/checkout';
import { ADDRESS_LIMITS, maskZipCode } from '@/lib/delivery';
import { InputField } from './fields';
import { useZipCode, type ZipCodeStatus } from './useZipCode';

type Key = Exclude<keyof DeliveryAddressInput, 'zipCode'>;

/** Na ordem da tela, depois do CEP. */
const FIELDS: { key: Key; label: string; autoComplete: string; placeholder?: string }[] = [
  { key: 'street', label: 'Rua', autoComplete: 'address-line1' },
  { key: 'number', label: 'Número', autoComplete: 'off', placeholder: 'Ex.: 45 ou S/N' },
  { key: 'complement', label: 'Complemento (opcional)', autoComplete: 'address-line2', placeholder: 'Ex.: casa 2, apto 101' },
  { key: 'neighborhood', label: 'Bairro', autoComplete: 'address-level3' },
  { key: 'city', label: 'Cidade', autoComplete: 'address-level2' },
  { key: 'state', label: 'UF', autoComplete: 'address-level1' },
  { key: 'reference', label: 'Ponto de referência (opcional)', autoComplete: 'off', placeholder: 'Ex.: em frente à padaria' },
];

const HINTS: Record<ZipCodeStatus, string | null> = {
  empty: 'Digite o CEP para preencher o endereço.',
  loading: 'Buscando o endereço…',
  found: null,
  notFound: null,
  failed: 'Não conseguimos consultar o CEP agora. Preencha o endereço.',
};

interface Props {
  slug: string;
  address: DeliveryAddressInput;
  errors: FieldErrors;
  onChange: (changes: Partial<DeliveryAddressInput>) => void;
}

/** O CEP vem primeiro e traz o resto travado: o cliente digita só número e complemento (ADR-0066). */
export function AddressFields({ slug, address, errors, onChange }: Props) {
  const zip = useZipCode(slug, address.zipCode, onChange);
  const open = zip.status === 'found' || zip.status === 'failed';
  /** O CEP trouxe este campo. */
  const locked = (key: Key) => key in (zip.address ?? {}) && !!zip.address?.[key as 'street'] && !!address[key];
  const zipErrors = zip.status === 'notFound' ? { 'deliveryAddress.zipCode': 'CEP não encontrado. Confira o número.' } : errors;

  return (
    <>
      <InputField
        label="CEP"
        errorKey="deliveryAddress.zipCode"
        errors={zipErrors}
        hint={HINTS[zip.status]}
        autoComplete="postal-code"
        inputMode="numeric"
        placeholder="00000-000"
        value={maskZipCode(address.zipCode ?? '')}
        onChange={(e) => zip.change(e.target.value)}
      />
      {FIELDS.map(({ key, label, autoComplete, placeholder }) => (
        <InputField
          key={key}
          label={label}
          errorKey={`deliveryAddress.${key}`}
          errors={errors}
          autoComplete={autoComplete}
          placeholder={placeholder}
          maxLength={ADDRESS_LIMITS[key]}
          value={address[key] ?? ''}
          readOnly={!open || locked(key)}
          onChange={(e) => onChange({ [key]: e.target.value })}
        />
      ))}
    </>
  );
}
