import type { ExpectedPaymentMethod } from '@/lib/api/types';
import type { CartPreview } from '@/lib/cart-preview';
import { formatKm } from '@/lib/delivery';
import { formatBRL } from '@/lib/money';
import { maskPhone } from '@/lib/phone';
import { PAYMENT_TEXT } from '@/lib/texts';
import { errorId, FieldError, InputField, RadioOption, TextareaField } from './fields';
import type { CheckoutFormState } from './useCheckoutForm';
import type { DeliveryQuoteState } from './useDeliveryQuote';

const PAYMENT_METHODS: ExpectedPaymentMethod[] = ['CASH', 'PIX', 'CARD'];

export function CustomerSection({ fields }: { fields: CheckoutFormState }) {
  const { form, errors, setField, remember, setRemember } = fields;
  return (
    <section className="card" aria-labelledby="dados-title">
      <h2 id="dados-title">Seus dados</h2>
      <InputField
        label="Nome"
        errorKey="customerName"
        errors={errors}
        name="name"
        autoComplete="name"
        maxLength={80}
        value={form.name}
        onChange={(e) => setField('name', e.target.value)}
      />
      <InputField
        label="Telefone (WhatsApp)"
        hint="O restaurante usa para falar com você sobre o pedido."
        errorKey="customerPhone"
        errors={errors}
        name="phone"
        type="tel"
        inputMode="tel"
        autoComplete="tel-national"
        placeholder="(34) 98888-7777"
        value={form.phone}
        onChange={(e) => setField('phone', maskPhone(e.target.value))}
      />
      <label className="option">
        <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
        <span className="option-body">Lembrar meus dados neste aparelho</span>
      </label>
    </section>
  );
}

export function PaymentSection({ fields }: { fields: CheckoutFormState }) {
  const { form, errors, setField } = fields;
  return (
    <section className="card" aria-labelledby="pagamento-title">
      <fieldset aria-describedby={errors.expectedPaymentMethod ? errorId('expectedPaymentMethod') : undefined}>
        <legend id="pagamento-title">Pagamento na {form.fulfillmentType === 'DELIVERY' ? 'entrega' : 'retirada'}</legend>
        {PAYMENT_METHODS.map((m) => (
          <RadioOption key={m} name="payment" checked={form.paymentMethod === m} onChange={() => setField('paymentMethod', m)}>
            {PAYMENT_TEXT[m]}
          </RadioOption>
        ))}
        <FieldError errorKey="expectedPaymentMethod" errors={errors} />
      </fieldset>
      {form.paymentMethod === 'CASH' && (
        <InputField
          label="Troco para quanto? (opcional)"
          hint="Deixe em branco se não precisar de troco."
          errorKey="changeFor"
          errors={errors}
          inputMode="decimal"
          placeholder="Ex.: 50,00"
          value={form.changeFor}
          onChange={(e) => setField('changeFor', e.target.value)}
        />
      )}
      <p className="muted small">O pagamento é feito no restaurante; nada é cobrado pela página.</p>
    </section>
  );
}

export function NotesSection({ fields, maxLength }: { fields: CheckoutFormState; maxLength: number }) {
  const { form, errors, setField } = fields;
  return (
    <section className="card" aria-labelledby="obs-title">
      <TextareaField
        label="Observações do pedido (opcional)"
        labelId="obs-title"
        hint={`${form.notes.length}/${maxLength}`}
        errorKey="notes"
        errors={errors}
        maxLength={maxLength}
        value={form.notes}
        onChange={(e) => setField('notes', e.target.value)}
        placeholder="Ex.: sem talher"
      />
    </section>
  );
}

/** Campo-isca (ADR-0045): invisível para gente e para leitor de tela. */
export function Honeypot({ fields }: { fields: CheckoutFormState }) {
  return (
    <div className="honeypot" aria-hidden="true">
      <label>
        Site
        <input
          type="text"
          name="website"
          tabIndex={-1}
          autoComplete="off"
          value={fields.form.website}
          onChange={(e) => fields.setField('website', e.target.value)}
        />
      </label>
    </div>
  );
}

export function TotalSection({ preview, delivery }: { preview: CartPreview; delivery: DeliveryQuoteState }) {
  const km = formatKm(delivery.quote?.distanceKm);
  return (
    <section className="card" aria-labelledby="total-title">
      <h2 id="total-title" className="visually-hidden">
        Total
      </h2>
      <p className="row-between">
        <span>Itens</span>
        <span className="price">{formatBRL(preview.itemsCents)}</span>
      </p>
      {delivery.isDelivery && (
        <p className="row-between">
          <span>Taxa de entrega</span>
          <span className="price">
            {delivery.state === 'valid' ? `${formatBRL(preview.deliveryFeeCents)}${km ? ` (${km})` : ''}` : 'a calcular'}
          </span>
        </p>
      )}
      <p className="row-between">
        <strong>Total</strong>
        <strong className="price">{formatBRL(preview.totalCents)}</strong>
      </p>
      <p className="muted small">O restaurante confirma o valor ao aceitar o pedido.</p>
    </section>
  );
}
