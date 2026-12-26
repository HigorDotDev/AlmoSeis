/** Código de entrega (ADR-0067): bem à vista, com os números separados e lidos um a um pelo leitor de tela. */
export function DeliveryCode({ code }: { code: string }) {
  return (
    <div className="delivery-code">
      <p className="delivery-code-label">Código de entrega</p>
      <p className="delivery-code-number" role="img" aria-label={`Código ${code.split('').join(' ')}`}>
        {code.slice(0, 3)} {code.slice(3)}
      </p>
      <p className="small">Diga este código ao entregador só quando receber o pedido.</p>
    </div>
  );
}
