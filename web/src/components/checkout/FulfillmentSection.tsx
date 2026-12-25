import type { DeliveryAddressInput, PublicStore } from '@/lib/api/types';
import type { FieldErrors } from '@/lib/checkout';
import { ADDRESS_LIMITS, describeDeliveryRule, describeQuote, QUOTE_STATE_TEXT } from '@/lib/delivery';
import { formatAddress } from '@/lib/texts';
import { errorId, FieldError, InputField, RadioOption } from './fields';
import type { CheckoutFields } from './useCheckoutForm';
import type { DeliveryQuoteState } from './useDeliveryQuote';

interface Props {
  store: PublicStore;
  form: CheckoutFields;
  errors: FieldErrors;
  delivery: DeliveryQuoteState;
  /** Aberto e com cardápio: dá para cotar. */
  isOpen: boolean;
  onTypeChange: (type: CheckoutFields['fulfillmentType']) => void;
  onAddressChange: (key: keyof DeliveryAddressInput, value: string) => void;
  onPickup: () => void;
}

export function FulfillmentSection({ store, form, errors, delivery, isOpen, onTypeChange, onAddressChange, onPickup }: Props) {
  return (
    <section className="card" aria-labelledby="receber-title">
      <fieldset aria-describedby={errors.fulfillmentType ? errorId('fulfillmentType') : undefined}>
        <legend id="receber-title">Como você quer receber</legend>
        <RadioOption name="fulfillment" checked={!delivery.isDelivery} disabled={!store.pickupAvailable} onChange={() => onTypeChange('PICKUP')}>
          Retirar no restaurante
          {store.address && <span className="option-desc">{formatAddress(store.address)}</span>}
        </RadioOption>
        <RadioOption name="fulfillment" checked={delivery.isDelivery} disabled={!store.deliveryAvailable} onChange={() => onTypeChange('DELIVERY')}>
          Entrega
          <span className="option-desc">
            {store.deliveryAvailable ? (describeDeliveryRule(store.deliveryRule) ?? 'Taxa calculada pelo endereço') : 'Indisponível agora'}
          </span>
        </RadioOption>
        <FieldError errorKey="fulfillmentType" errors={errors} />
      </fieldset>

      {delivery.isDelivery && store.deliveryAvailable && (
        <fieldset>
          <legend>Endereço de entrega</legend>
          <AddressFields address={form.address} errors={errors} cityHint={store.address?.city ?? undefined} onChange={onAddressChange} />
          <QuoteBox delivery={delivery} isOpen={isOpen} />
          <FieldError errorKey="deliveryQuoteId" errors={errors} />
          {delivery.offerPickup && (
            <button type="button" className="btn btn-primary btn-block" style={{ marginTop: '0.5rem' }} onClick={onPickup}>
              Retirar no local
            </button>
          )}
        </fieldset>
      )}
    </section>
  );
}

const ADDRESS_FIELDS: { key: keyof DeliveryAddressInput; label: string; autoComplete: string; placeholder?: string }[] = [
  { key: 'street', label: 'Rua', autoComplete: 'address-line1' },
  { key: 'number', label: 'Número', autoComplete: 'off', placeholder: 'Ex.: 45 ou S/N' },
  { key: 'complement', label: 'Complemento (opcional)', autoComplete: 'address-line2', placeholder: 'Ex.: casa 2, apto 101' },
  { key: 'neighborhood', label: 'Bairro', autoComplete: 'address-level3' },
  { key: 'city', label: 'Cidade (opcional)', autoComplete: 'address-level2' },
  { key: 'zipCode', label: 'CEP (opcional)', autoComplete: 'postal-code', placeholder: '00000-000' },
  { key: 'reference', label: 'Ponto de referência (opcional)', autoComplete: 'off', placeholder: 'Ex.: em frente à padaria' },
];

function AddressFields({
  address,
  errors,
  cityHint,
  onChange,
}: {
  address: DeliveryAddressInput;
  errors: FieldErrors;
  cityHint: string | undefined;
  onChange: Props['onAddressChange'];
}) {
  return ADDRESS_FIELDS.map(({ key, label, autoComplete, placeholder }) => (
    <InputField
      key={key}
      label={label}
      errorKey={`deliveryAddress.${key}`}
      errors={errors}
      autoComplete={autoComplete}
      inputMode={key === 'zipCode' ? 'numeric' : undefined}
      placeholder={key === 'city' ? cityHint : placeholder}
      maxLength={ADDRESS_LIMITS[key]}
      value={address[key] ?? ''}
      onChange={(e) => onChange(key, e.target.value)}
    />
  ));
}

/** O que a API entendeu do endereço e a taxa; sem cotação válida, o botão de calcular. */
function QuoteBox({ delivery, isOpen }: { delivery: DeliveryQuoteState; isOpen: boolean }) {
  const { quote, state, quoting, secondsLeft } = delivery;
  return (
    <div aria-live="polite">
      {quote && state === 'valid' ? (
        <div className="notice notice-success">
          <p>
            Encontramos: <strong>{quote.formattedAddress}</strong>
          </p>
          <p>
            <strong>{describeQuote(quote)}</strong>
          </p>
          <p className="small">Confira o endereço. Se não for esse, corrija e calcule de novo.</p>
        </div>
      ) : (
        <>
          {(state === 'stale' || state === 'expired') && <p className="notice notice-warning">{QUOTE_STATE_TEXT[state]}</p>}
          <button type="button" className="btn btn-block" onClick={delivery.calculate} disabled={quoting || secondsLeft > 0 || !isOpen}>
            {quoting ? 'Calculando…' : secondsLeft > 0 ? `Aguarde ${secondsLeft} s` : 'Calcular taxa de entrega'}
          </button>
        </>
      )}
    </div>
  );
}
