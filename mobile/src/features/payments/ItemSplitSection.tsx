import { View } from 'react-native';

import { Button, Card, Chip, QuantityStepper, Row, Text, space, useColors } from '@/components/ui';
import { formatBRL } from '@/lib/money';

import { formatShare, MAX_DIVISOR, type LineSplit } from './itemSplit';
import type { ItemSplitState } from './useItemSplit';

/** "Por itens" do Receber: quantas unidades (ou partes) de cada item a pessoa da vez vai pagar. */
export function ItemSplitSection({ split, onChange }: { split: ItemSplitState; onChange: () => void }) {
  const change = (action: () => void) => () => {
    action();
    onChange();
  };
  return (
    <View style={{ gap: space.sm }}>
      <Text muted>Marque o que esta pessoa vai pagar. Para rachar um item, toque em “Dividir”.</Text>
      {split.unassignedCents > 0 ? (
        <Text variant="small" muted>
          {formatBRL(split.unassignedCents)} já recebidos sem itens marcados neste aparelho. Esse valor já saiu do saldo.
        </Text>
      ) : null}
      {split.lines.map((l) => (
        <Line key={l.id} line={l} onSelect={(n) => change(() => split.select(l.id, n))()} onDivide={(n) => change(() => split.divide(l, n))()} />
      ))}
      <Button title="Marcar tudo o que falta" variant="secondary" onPress={change(split.selectAll)} />
    </View>
  );
}

function Line({ line: l, onSelect, onDivide }: { line: LineSplit; onSelect: (parts: number) => void; onDivide: (divisor: number) => void }) {
  const c = useColors();
  const left = l.totalParts - l.paidParts;
  const single = l.quantity === 1;
  return (
    <Card style={l.selectedParts > 0 ? { borderColor: c.primary, borderWidth: 2 } : undefined}>
      <Row style={{ justifyContent: 'space-between' }}>
        <View style={{ flex: 1 }}>
          <Text style={{ fontWeight: '700' }}>
            {l.quantity}× {l.name}
          </Text>
          {l.detail ? (
            <Text variant="small" muted>
              {l.detail}
            </Text>
          ) : null}
          <Text variant="small" muted>
            {formatBRL(l.totalCents)}
            {l.paidParts > 0 && left > 0 ? ` · falta ${formatShare(left, l.divisor)}` : ''}
          </Text>
        </View>
        {left > 0 ? (
          <QuantityStepper label={l.name} max={left} value={l.selectedParts} text={formatShare(l.selectedParts, l.divisor)} onChange={onSelect} />
        ) : (
          <Text style={{ color: c.success, fontWeight: '700' }}>Pago</Text>
        )}
      </Row>
      {left > 0 ? (
        <Row style={{ justifyContent: 'space-between', flexWrap: 'wrap' }}>
          {l.divisor === 1 ? (
            <Chip label={`Dividir ${l.name}`} onPress={() => onDivide(2)} />
          ) : (
            <Row>
              <Text>{single ? 'Dividir em' : 'Dividir cada em'}</Text>
              <QuantityStepper label={`partes de ${l.name}`} min={l.minDivisor} max={Math.max(MAX_DIVISOR - (MAX_DIVISOR % l.minDivisor), l.minDivisor)} step={l.minDivisor} value={l.divisor} onChange={onDivide} />
            </Row>
          )}
          {l.selectedParts > 0 ? <Text style={{ fontWeight: '700' }}>{formatBRL(l.selectedCents)}</Text> : null}
        </Row>
      ) : null}
    </Card>
  );
}
