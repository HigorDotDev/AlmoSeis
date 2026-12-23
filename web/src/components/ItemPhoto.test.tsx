import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ItemPhoto } from './ItemPhoto';

describe('foto do item (ADR-0064)', () => {
  it('sem foto, a moldura tem o tamanho da foto e fica fora do leitor de tela', () => {
    const html = renderToStaticMarkup(<ItemPhoto src={null} kind="beverage" />);
    expect(html).toContain('class="dish-img dish-img-empty"');
    expect(html).toContain('aria-hidden="true"');
    expect(html).not.toContain('<img');
  });

  it('com foto, mostra a foto e nenhuma moldura', () => {
    const html = renderToStaticMarkup(<ItemPhoto src="https://img.test/a.jpg" kind="dish" small />);
    expect(html).toContain('src="https://img.test/a.jpg"');
    expect(html).toContain('dish-img-small');
    expect(html).not.toContain('dish-img-empty');
  });
});
