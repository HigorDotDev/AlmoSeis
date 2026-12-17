/** CPF e CNPJ do cadastro (ADR-0062 item 9): as mesmas regras do servidor (`BrazilianDocument`). */
import { cleanDocument, isValidDocument, maskDocument } from '@/lib/phone';

describe('documento do estabelecimento', () => {
  it.each(['529.982.247-25', '11222333000181', '12.ABC.345/01DE-35', '12abc34501de35'])('aceita %s', (d) => {
    expect(isValidDocument(d)).toBe(true);
  });

  it.each(['', '529.982.247-24', '111.111.111-11', '11.222.333/0001-82', '00000000000000', '12ABC34501DE34', '12ABC34501DEA5', '1234'])('recusa %s', (d) => {
    expect(isValidDocument(d)).toBe(false);
  });

  it('mascara enquanto digita, com e sem letras', () => {
    expect(maskDocument('52998')).toBe('529.98');
    expect(maskDocument('52998224725')).toBe('529.982.247-25');
    expect(maskDocument('11222333000181')).toBe('11.222.333/0001-81');
    expect(maskDocument('12abc34501de35')).toBe('12.ABC.345/01DE-35');
    expect(maskDocument('12abc3')).toBe('12.ABC.3');
    expect(maskDocument(maskDocument('12abc34501d'))).toBe('12.ABC.345/01D');
    expect(cleanDocument('12.ABC.345/01DE-35')).toBe('12ABC34501DE35');
  });
});
