import type { Order } from '@/api/types';
import { describeSelection, formatShare, lineSplit, selectedShares, selectionCents, selectionLabel, splitLines, type Shares, type SplitLine } from '@/features/payments/itemSplit';

const burger: SplitLine = { id: 'burger', name: 'X-Burguer', detail: null, quantity: 3, totalCents: 7500 };
const coke: SplitLine = { id: 'coke', name: 'Coca-Cola 2 L', detail: null, quantity: 1, totalCents: 1400 };

describe('divisão por itens (ADR-0021)', () => {
  it('três pessoas: cada uma um hambúrguer e um terço da Coca; a soma fecha no total', () => {
    const paid: Shares[] = [];
    const amounts: number[] = [];
    let balance = 8900;
    for (let person = 0; person < 3; person++) {
      const lines = [lineSplit(burger, paid, undefined, 1), lineSplit(coke, paid, 3, 1)];
      const cents = selectionCents(lines, balance);
      expect(describeSelection(lines)).toBe('1 X-Burguer, 1/3 Coca-Cola 2 L');
      amounts.push(cents);
      balance -= cents;
      paid.push(selectedShares(lines));
    }
    expect(amounts).toEqual([2966, 2967, 2967]);
    expect(balance).toBe(0);
    const done = lineSplit(coke, paid, 3, 1);
    expect([done.paidParts, done.totalParts, done.selectedParts]).toEqual([3, 3, 0]);
  });

  it('um inteiro pago e o outro rachado; o divisor só anda no que cabe no já pago', () => {
    const two = { ...burger, quantity: 2, totalCents: 5000 };
    const afterWhole = lineSplit(two, [{ burger: { parts: 1, of: 1 } }], 2, 1);
    expect([afterWhole.paidParts, afterWhole.totalParts, afterWhole.selectedCents]).toEqual([2, 4, 1250]);
    // 1/3 pago: 2 não serve, volta para terços.
    const third = lineSplit(coke, [{ coke: { parts: 1, of: 3 } }], 2, 0);
    expect([third.divisor, third.minDivisor, third.paidParts]).toEqual([3, 3, 1]);
    expect(lineSplit(coke, [{ coke: { parts: 1, of: 3 } }], 6, 0).paidParts).toBe(2);
    // Meio de um pagamento e um terço de outro (o do meio foi estornado): sextos.
    expect(lineSplit(two, [{ burger: { parts: 1, of: 2 } }, { burger: { parts: 1, of: 3 } }], undefined, 0)).toMatchObject({ divisor: 6, paidParts: 5, totalParts: 12 });
  });

  it('nunca passa do saldo, e quem fica com o resto paga o saldo', () => {
    expect(selectionCents([lineSplit(burger, [], undefined, 2), lineSplit(coke, [], undefined, 0)], 3000)).toBe(3000);
    expect(selectionCents([lineSplit(burger, [], undefined, 3), lineSplit(coke, [], undefined, 1)], 9000)).toBe(9000);
    expect(selectionCents([lineSplit(burger, [], undefined, 0), lineSplit(coke, [], undefined, 0)], 9000)).toBe(0);
  });

  it('quantidade diminuída depois do pagamento não deixa parte negativa', () => {
    expect(lineSplit({ ...burger, quantity: 1, totalCents: 2500 }, [{ burger: { parts: 2, of: 1 } }], undefined, 1)).toMatchObject({ paidParts: 1, totalParts: 1, selectedParts: 0, selectedCents: 0 });
  });

  it('textos: fração reduzida e rótulo de até 30 caracteres', () => {
    expect([formatShare(0, 3), formatShare(2, 4), formatShare(3, 3), formatShare(3, 2)]).toEqual(['0', '1/2', '1', '1 e 1/2']);
    const label = selectionLabel([lineSplit(burger, [], undefined, 1), lineSplit(coke, [], 3, 1)]);
    expect(label).toBe('1 X-Burguer, 1/3 Coca-Cola 2 L');
    const long = selectionLabel([lineSplit(burger, [], undefined, 1), lineSplit({ ...coke, name: 'Coca-Cola Zero 2 litros' }, [], 3, 1)]);
    expect(long.length).toBeLessThanOrEqual(30);
    expect(long.endsWith('…')).toBe(true);
  });

  it('pesagem e taxa de entrega também se dividem; o que não custa nada fica fora', () => {
    const order = { items: [], weighings: [{ id: 'w', weightGrams: 452, amount: '27.07' }], deliveryFee: '5.00' } as unknown as Order;
    expect(splitLines(order).map((l) => [l.name, l.totalCents])).toEqual([['Pesagem 0,452 kg', 2707], ['Taxa de entrega', 500]]);
    expect(splitLines({ ...order, deliveryFee: '0.00' })).toHaveLength(1);
  });
});
