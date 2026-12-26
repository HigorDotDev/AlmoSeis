import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { DeliveryCode } from './DeliveryCode';

describe('código de entrega (ADR-0067)', () => {
  it('mostra os 6 números, com zero à esquerda, e o aviso de só entregar na hora', () => {
    const html = renderToStaticMarkup(<DeliveryCode code="048213" />);
    expect(html).toContain('048 213');
    expect(html).toContain('aria-label="Código 0 4 8 2 1 3"');
    expect(html).toContain('só quando receber o pedido');
  });
});
