'use client';

import Link from 'next/link';
import { useEffect, useRef } from 'react';
import type { PublicStore } from '@/lib/api/types';
import { cartOrderType, ORDER_TYPE_TEXT } from '@/lib/cart';
import { previewCart } from '@/lib/cart-preview';
import { validateCart } from '@/lib/cart-validation';
import { catalogOf, storeSections } from '@/lib/fixed-menu';
import { useCart, useLiveStore } from '@/lib/hooks';
import { STORE_STATUS_TEXT } from '@/lib/texts';
import { CartChangedNotice, QuoteChangedNotice } from './checkout/ChangeNotices';
import { CustomerSection, Honeypot, NotesSection, PaymentSection, TotalSection } from './checkout/FormSections';
import { FulfillmentSection } from './checkout/FulfillmentSection';
import { ItemsSection } from './checkout/ItemsSection';
import { TURNSTILE_SITE_KEY, useCaptcha } from './checkout/useCaptcha';
import { useCheckoutForm } from './checkout/useCheckoutForm';
import { useDeliveryQuote } from './checkout/useDeliveryQuote';
import { useSubmitOrder } from './checkout/useSubmitOrder';
import { PageFooter } from './PageFooter';
import { PrivacyNotice } from './PrivacyNotice';
import { Turnstile } from './Turnstile';

export function CheckoutClient({ initialStore }: { initialStore: PublicStore }) {
  const { store, refresh } = useLiveStore(initialStore);
  const { slug, limits } = store;
  const { cart, update, hydrated } = useCart(slug);

  const fields = useCheckoutForm(store);
  const { captcha, widget, setToken } = useCaptcha(Boolean(TURNSTILE_SITE_KEY) && (store.privacy?.thirdParties ?? []).includes('ANTI_BOT'));
  const delivery = useDeliveryQuote({ store, fields, captcha, refreshStore: () => void refresh() });

  // O cardápio da seção do carrinho (um tipo por pedido, Q-317): marmita → `menu`; à la carte → `fixedMenu`.
  const catalog = catalogOf(store);
  const cartType = cartOrderType(cart);
  const sectionOffered = !cartType || storeSections(store).includes(cartType);
  const hasMenu = sectionOffered && Boolean(cartType === 'A_LA_CARTE' ? catalog.fixedMenu : catalog.menu);
  const isOpen = store.status === 'OPEN' && hasMenu;
  const preview = hasMenu ? previewCart(cart, catalog, delivery.feeCents) : null;
  const issues = hasMenu ? validateCart(cart, catalog, limits) : [];

  const order = useSubmitOrder({
    store,
    cart,
    updateCart: update,
    preview,
    cartHasIssues: issues.length > 0,
    fields,
    delivery,
    captcha,
    refreshStore: refresh,
  });

  const { message } = order;
  const messageRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (message) messageRef.current?.focus();
  }, [message]);

  function changeFulfillment(type: 'PICKUP' | 'DELIVERY') {
    fields.setField('fulfillmentType', type);
    delivery.setOfferPickup(false);
  }

  function switchToPickup() {
    changeFulfillment('PICKUP');
    fields.mergeErrors({ deliveryQuoteId: undefined });
    order.dropQuoteChange();
  }

  if (!hydrated) {
    return (
      <main id="conteudo" className="page">
        <p className="muted">Carregando seu pedido…</p>
      </main>
    );
  }

  if (cart.lines.length === 0) {
    return (
      <main id="conteudo" className="page">
        <h1>Seu pedido</h1>
        <p>Seu pedido está vazio.</p>
        <Link href={`/${slug}`} className="btn btn-primary">
          Ver o cardápio
        </Link>
        <PageFooter />
      </main>
    );
  }

  return (
    <main id="conteudo" className="page">
      <p>
        <Link href={`/${slug}`}>← Voltar ao cardápio</Link>
      </p>
      <h1>Seu pedido</h1>
      <p className="muted small">{store.name}</p>

      {store.status !== 'OPEN' && (
        <div className="notice notice-warning" role="status">
          <strong>{STORE_STATUS_TEXT[store.status].title}</strong>
          <p>{STORE_STATUS_TEXT[store.status].body}</p>
        </div>
      )}
      {cartType && !sectionOffered && (
        <div className="notice notice-warning" role="status">
          Este restaurante não vende {ORDER_TYPE_TEXT[cartType]} pela página agora. Tire os itens do pedido para continuar.
        </div>
      )}
      {store.status === 'OPEN' && sectionOffered && !hasMenu && (
        <div className="notice notice-warning" role="status">
          {cartType === 'A_LA_CARTE' ? 'O cardápio da página não está disponível agora.' : 'O cardápio de hoje ainda não foi publicado.'}
        </div>
      )}

      <div ref={messageRef} tabIndex={-1}>
        {message && (
          <div className={`notice notice-${message.tone}`} role={message.tone === 'danger' ? 'alert' : 'status'}>
            {message.text}
            {order.secondsLeft > 0 && <p>Você poderá tentar de novo em {order.secondsLeft} s.</p>}
          </div>
        )}
      </div>

      {order.cartChanged && <CartChangedNotice slug={slug} cart={order.cartChanged} onAccept={order.acceptCartChange} />}

      <ItemsSection
        slug={slug}
        cart={cart}
        preview={preview}
        issues={issues}
        limits={limits}
        lineErrors={order.lineErrors}
        itemsError={order.itemsError}
        onEdit={order.editCart}
      />

      <form
        onSubmit={(e) => {
          e.preventDefault();
          void order.submit();
        }}
        noValidate
      >
        <CustomerSection fields={fields} />
        <FulfillmentSection
          store={store}
          form={fields.form}
          errors={fields.errors}
          delivery={delivery}
          isOpen={isOpen}
          onTypeChange={changeFulfillment}
          onAddressChange={(key, value) => {
            fields.setAddress(key, value);
            delivery.setOfferPickup(false);
          }}
          onPickup={switchToPickup}
        />
        {order.quoteChanged && (
          <QuoteChangedNotice
            quote={order.quoteChanged}
            itemsCents={preview?.itemsCents ?? null}
            disabled={order.submitting}
            onAccept={order.acceptQuoteChange}
            onPickup={store.pickupAvailable ? switchToPickup : null}
          />
        )}
        <PaymentSection fields={fields} />
        <NotesSection fields={fields} maxLength={limits.notesMaxLength} />
        <Honeypot fields={fields} />
        {preview && <TotalSection preview={preview} delivery={delivery} />}

        <PrivacyNotice privacy={store.privacy} storeName={store.name} />

        {captcha.enabled && isOpen && (
          <div style={{ marginBottom: '1rem' }}>
            <Turnstile
              ref={widget}
              siteKey={TURNSTILE_SITE_KEY}
              onToken={setToken}
              onError={(text) => order.setMessage({ tone: 'warning', text })}
            />
          </div>
        )}

        <button
          type="submit"
          className="btn btn-primary btn-block"
          disabled={!isOpen || order.blocked}
          aria-describedby={captcha.waiting ? 'captcha-hint' : undefined}
        >
          {order.submitting ? 'Enviando…' : order.secondsLeft > 0 ? `Aguarde ${order.secondsLeft} s` : 'Enviar pedido'}
        </button>
        {captcha.waiting && isOpen && (
          <p id="captcha-hint" className="muted small">
            Aguardando a verificação anti-robô…
          </p>
        )}
      </form>

      <PageFooter />
    </main>
  );
}
