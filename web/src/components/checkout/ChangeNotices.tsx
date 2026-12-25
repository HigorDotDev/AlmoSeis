import Link from 'next/link';
import type { DeliveryQuote, RecalculatedCart } from '@/lib/api/types';
import { describeQuote } from '@/lib/delivery';
import { formatApiMoney, formatBRL, parseMoney } from '@/lib/money';

/** `409 CartChanged`: o que mudou no pedido, para o cliente aceitar antes de reenviar. */
export function CartChangedNotice({ slug, cart, onAccept }: { slug: string; cart: RecalculatedCart; onAccept: () => void }) {
  return (
    <section className="card" aria-labelledby="cart-changed-title">
      <h2 id="cart-changed-title">Seu pedido mudou</h2>
      <p>Confira os itens e os valores atualizados pelo restaurante:</p>
      <ul className="list">
        {cart.items.map((item) => (
          <li key={item.index} className="row-between">
            <span>
              {item.name}
              {!item.available && (
                <>
                  {' '}
                  <span className="badge">Acabou</span>
                </>
              )}
            </span>
            <span className="price">{item.available ? formatApiMoney(item.lineTotal) : 'sai do pedido'}</span>
          </li>
        ))}
      </ul>
      <p className="row-between">
        <strong>Novo total</strong>
        <span className="price">{formatApiMoney(cart.totalAmount)}</span>
      </p>
      <div className="stack">
        <button type="button" className="btn btn-primary btn-block" onClick={onAccept}>
          Aceitar as mudanças
        </button>
        <Link href={`/${slug}`} className="btn btn-block">
          Mudar meu pedido
        </Link>
      </div>
    </section>
  );
}

interface QuoteChangedProps {
  quote: DeliveryQuote;
  itemsCents: number | null;
  disabled: boolean;
  onAccept: () => void;
  /** `null`: o restaurante não tem retirada. */
  onPickup: (() => void) | null;
}

/** `409 DeliveryQuoteChanged`: a taxa nova; confirmar reenvia com ela. */
export function QuoteChangedNotice({ quote, itemsCents, disabled, onAccept, onPickup }: QuoteChangedProps) {
  return (
    <section className="card" aria-labelledby="quote-changed-title">
      <h2 id="quote-changed-title">A taxa de entrega mudou</h2>
      <p>
        {describeQuote(quote)} para <strong>{quote.formattedAddress}</strong>.
      </p>
      {itemsCents !== null && (
        <p className="row-between">
          <strong>Novo total</strong>
          <span className="price">{formatBRL(itemsCents + parseMoney(quote.deliveryFee))}</span>
        </p>
      )}
      <div className="stack">
        <button type="button" className="btn btn-primary btn-block" onClick={onAccept} disabled={disabled}>
          Confirmar e enviar
        </button>
        {onPickup && (
          <button type="button" className="btn btn-block" onClick={onPickup}>
            Prefiro retirar no local
          </button>
        )}
      </div>
    </section>
  );
}
