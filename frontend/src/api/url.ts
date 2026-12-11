/** Empty configuration keeps requests relative for the local Vite proxy. */
export function resolveApiUrl(path: string, baseUrl = import.meta.env.VITE_API_BASE_URL): string {
  const base = baseUrl?.trim().replace(/\/+$/, '') ?? '';
  if (!base) return path;
  const url = new URL(base);
  if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password
      || url.search || url.hash || url.pathname !== '/') {
    throw new Error('VITE_API_BASE_URL must be an HTTP(S) origin.');
  }
  return base + path;
}
