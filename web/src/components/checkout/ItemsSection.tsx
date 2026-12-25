import Link from 'next/link';
import type { PublicLimits } from '@/lib/api/types';
import { removeLine, setQuantity, type Cart } from '@/lib/cart';
import type { CartPreview } from '@/lib/cart-preview';
import { describeIssue, type CartIssue } from '@/lib/cart-validation';
import { formatBRL } from '@/lib/money';
import { Stepper } from '../Stepper';

interface Props {
  slug: string;
  cart: Cart;
  preview: CartPreview | null;
  issues: CartIssue[];
  limits: PublicLimits;
  /** Erros da API: por linha (`id`) e do pedido todo. */
  lineErrors: Record<string, string>;
  itemsError: string | null;
  onEdit: (change: (cart: Cart) => Cart) => void;
}

export function ItemsSection({ slug, cart, preview, issues, limits, lineErrors, itemsError, onEdit }: Props) {
  return (
    <section className="card" aria-labelledby="itens-title">
      <h2 id="itens-title">Itens</h2>
      {issues
        .filter((issue) => !('lineId' in issue))
        .map((issue) => (
          <p key={issue.code} className="field-error">
            {describeIssue(issue)}
          </p>
        ))}
      {itemsError && <p className="field-error">{itemsError}</p>}
      <ul className="list">
        {cart.lines.map((line, index) => {
          const linePreview = preview?.lines[index];
          const title = linePreview?.title ?? 'Item';
          return (
            <li key={line.id}>
              <div className="row-between">
                <strong>
                  {line.quantity}× {title}
                </strong>
                <span className="price">{linePreview ? formatBRL(linePreview.lineCents) : '—'}</span>
              </div>
              {linePreview?.details.map((d, i) => (
                <p key={i} className="muted small">
                  {d}
                </p>
              ))}
              {issues
                .filter((issue) => 'lineId' in issue && issue.lineId === line.id)
                .map((issue) => (
                  <p key={issue.code} className="field-error">
                    {describeIssue(issue)}
                  </p>
                ))}
              {lineErrors[line.id] && <p className="field-error">{lineErrors[line.id]}</p>}
              <div className="row-between">
                <Stepper
                  label={title}
                  value={line.quantity}
                  min={1}
                  max={limits.maxQuantityPerLine}
                  onChange={(q) => onEdit((c) => setQuantity(c, line.id, q, limits.maxQuantityPerLine))}
                />
                <button type="button" className="btn-link" onClick={() => onEdit((c) => removeLine(c, line.id))}>
                  Remover <span className="visually-hidden">{title}</span>
                </button>
              </div>
            </li>
          );
        })}
      </ul>
      <p>
        <Link href={`/${slug}`}>+ Adicionar mais itens</Link>
      </p>
    </section>
  );
}
