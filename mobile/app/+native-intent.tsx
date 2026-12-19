/**
 * Links externos (08 §8.7): `deliverei://convite/K7P3QZ` e `https://deliverei.app.br/convite/K7P3QZ` → convite;
 * `https://deliverei.app.br/redefinir-senha?token=…` (e-mail de ADR-0040) → nova senha.
 */
export function redirectSystemPath({ path }: { path: string; initial: boolean }): string {
  try {
    const url = new URL(path, 'deliverei://app');
    const segments = url.pathname.split('/').filter(Boolean);
    // deliverei://convite/X chega com "convite" como host.
    if (url.host === 'convite' && segments[0]) return `/invitation/${segments[0]}`;
    if (segments[0] === 'convite' && segments[1]) return `/invitation/${segments[1]}`;
    if (segments[0] === 'redefinir-senha' || url.host === 'redefinir-senha') {
      const token = url.searchParams.get('token');
      return token ? `/reset-password?emailToken=${encodeURIComponent(token)}` : '/reset-password';
    }
    return path;
  } catch {
    return '/';
  }
}
