import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ChoicePhoto, ItemPhoto } from './ItemPhoto';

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

  it('opções: sem nenhuma foto na lista, nada; com uma, as outras mostram a moldura', () => {
    const plain = [{ imageUrl: null }, {}];
    expect(renderToStaticMarkup(<ChoicePhoto item={plain[0]!} list={plain} kind="addon" />)).toBe('');
    const mixed = [{ imageUrl: 'https://img.test/bacon.jpg' }, { imageUrl: null }];
    expect(renderToStaticMarkup(<ChoicePhoto item={mixed[0]!} list={mixed} kind="addon" />)).toContain('src="https://img.test/bacon.jpg"');
    expect(renderToStaticMarkup(<ChoicePhoto item={mixed[1]!} list={mixed} kind="addon" />)).toContain('dish-img-empty');
  });
});
