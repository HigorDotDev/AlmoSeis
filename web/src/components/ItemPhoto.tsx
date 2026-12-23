export type ItemPhotoKind = 'dish' | 'beverage' | 'combo';

const PATHS: Record<ItemPhotoKind, string> = {
  // Garfo e faca
  dish: 'M7 3v7M4.5 3v4.5a2.5 2.5 0 0 0 5 0V3M7 10v11M17 3c-2 1.5-3 4-3 7v3h3M17 3v18',
  // Copo com canudo
  beverage: 'M5 8h14l-1.6 13H6.6L5 8ZM12 8l1.5-5H17M5.7 13h12.6',
  // Sacola
  combo: 'M5 8h14l1 13H4L5 8ZM9 11V7a3 3 0 0 1 6 0v4',
};

/** Foto do item ou, sem foto, a moldura do mesmo tamanho (ADR-0064). Decorativa: o nome está sempre ao lado. */
export function ItemPhoto({ src, kind, small = false }: { src: string | null; kind: ItemPhotoKind; small?: boolean }) {
  const px = small ? 40 : 56;
  const className = small ? 'dish-img dish-img-small' : 'dish-img';
  if (src) return <img className={className} src={src} alt="" loading="lazy" width={px} height={px} />;
  return (
    <span className={`${className} dish-img-empty`} aria-hidden="true">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" focusable="false">
        <path d={PATHS[kind]} />
      </svg>
    </span>
  );
}
