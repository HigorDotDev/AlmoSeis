import { describe, expect, it } from 'vitest';
import { formatDateTime, formatTime } from './texts';

describe('horários no fuso do restaurante', () => {
  it('usa o fuso informado pela API e, sem ele, o de São Paulo', () => {
    expect(formatTime('2026-10-27T15:00:00Z', 'America/Manaus')).toBe('11:00');
    expect(formatTime('2026-10-27T15:00:00Z')).toBe('12:00');
    expect(formatDateTime('2026-10-27T02:00:00Z', 'America/Manaus')).toContain('26/10');
  });
});
