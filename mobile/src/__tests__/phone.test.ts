import { maskBR, phoneEdit, toE164 } from '@/lib/phone';

describe('telefone', () => {
  it('tira o +55 e o 0 de longa distância', () => {
    for (const typed of ['(34) 99999-1234', '034 99999-1234', '+55 34 99999-1234', '+55 034 99999-1234']) {
      expect(toE164(typed)).toBe('+5534999991234');
      expect(maskBR(typed)).toBe('(34) 99999-1234');
    }
    expect(toE164('55 99999-1234')).toBe('+5555999991234'); // DDD 55
    expect(toE164('(34) 9999')).toBeNull();
  });

  it('edição: incompleto é inválido (não apaga); vazio apaga; igual não vai', () => {
    const saved = '+5534999991234';
    expect(phoneEdit('(34) 99999-1234', saved)).toEqual({ kind: 'unchanged' });
    expect(phoneEdit('(34) 99999-12', saved)).toEqual({ kind: 'invalid' });
    expect(phoneEdit('', saved)).toEqual({ kind: 'changed', value: null });
    expect(phoneEdit('', null)).toEqual({ kind: 'unchanged' });
    expect(phoneEdit('(34) 98888-7777', saved)).toEqual({ kind: 'changed', value: '+5534988887777' });
  });
});
