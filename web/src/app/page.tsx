import type { Metadata } from 'next';
import { BrandLogo } from '@/components/BrandLogo';

export const metadata: Metadata = { title: 'Deliverei', robots: { index: false, follow: false } };

/** A raiz fica reservada ao marketplace da Fase 3 (ADR-0044 item 17). Por enquanto, só um aviso. */
export default function Home() {
  return (
    <main id="conteudo" className="page">
      <h1>
        <BrandLogo className="brand-logo" />
      </h1>
      <p>Para fazer um pedido, abra o link que o restaurante enviou.</p>
    </main>
  );
}
