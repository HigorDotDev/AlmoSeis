import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { PublicStore } from '@/lib/api/types';
import { ogImage } from '@/lib/og';
import { StoreHeader } from './StoreHeader';

const store = (over: Partial<PublicStore>) =>
  ({ slug: 'ana', status: 'OPEN', name: 'Lanches da Ana', bannerUrl: null, profileImageUrl: null, sections: [], address: null, contactPhone: null, hoursText: null, menu: null, fixedMenu: null, deliveryRule: null, ...over }) as unknown as PublicStore;

describe('personalização da página (ADR-0063)', () => {
  it('sem imagens, só o nome', () => {
    const html = renderToStaticMarkup(<StoreHeader store={store({})} />);
    expect(html).toContain('Lanches da Ana');
    expect(html).not.toContain('<img');
  });

  it('banner e foto de perfil, com o nome sempre visível', () => {
    const html = renderToStaticMarkup(<StoreHeader store={store({ bannerUrl: 'https://img.teste/b.jpg', profileImageUrl: 'https://img.teste/p.jpg' })} />);
    expect(html).toContain('src="https://img.teste/b.jpg"');
    expect(html).toContain('src="https://img.teste/p.jpg"');
    expect(html).toContain('store-identity-over');
    expect(html).toContain('<h1>Lanches da Ana</h1>');
  });

  it('a prévia do link usa o banner; sem ele, a foto de perfil', () => {
    expect(ogImage(store({ bannerUrl: 'b', profileImageUrl: 'p' }))).toBe('b');
    expect(ogImage(store({ profileImageUrl: 'p' }))).toBe('p');
    expect(ogImage(store({}))).toBeNull();
  });
});
