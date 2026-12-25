import { changeText, entityLabel, operationLabel } from '@/lib/auditText';

describe('textos do histórico', () => {
  it('item incluído e removido (o que saiu está no before)', () => {
    expect(changeText(null, { itemId: 'x', name: 'X-Burguer', quantity: 2, lineTotal: '44.00', orderTotal: '57.00' })?.replace(/ /g, ' ')).toBe(
      '2× X-Burguer · R$ 44,00 · total do pedido R$ 57,00',
    );
    expect(changeText({ itemId: 'x', name: 'X-Burguer', quantity: 2, lineTotal: '44.00' }, { orderTotal: '13.00' })?.replace(/ /g, ' ')).toBe(
      '2× X-Burguer · R$ 44,00 · total do pedido R$ 13,00',
    );
  });

  it('status em português; campo desconhecido não vira código na tela', () => {
    expect(changeText({ productionStatus: 'OPEN' }, { productionStatus: 'IN_PROGRESS', whatever: { a: 1 } })).toBe('Em produção');
    expect(changeText(null, { whatever: 'X' })).toBeNull();
    expect(operationLabel('ProductionStatusChanged')).toBe('Status de produção');
    expect(operationLabel('SomethingNew')).toBe('Outra operação');
    expect(entityLabel('DAILY_CLOSING')).toBe('Fechamento');
  });
});
