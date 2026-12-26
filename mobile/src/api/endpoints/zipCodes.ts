import { apiRequest } from '../client';
import type { ZipCodeAddress } from '../types';

/** CEP → endereço (06 §6.8, ADR-0066). */
export const zipCodesApi = {
  get: (zipCode: string) => apiRequest<ZipCodeAddress>('GET', `/zip-codes/${zipCode}`),
};
