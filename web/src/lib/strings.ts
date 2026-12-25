/** Texto digitado → corpo da API: sem espaços nas pontas; vazio → `null`. */
export function blankToNull(value: string | null | undefined): string | null {
  return value?.trim() || null;
}
