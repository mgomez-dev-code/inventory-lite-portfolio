import { afterEach, describe, expect, it, vi } from 'vitest';
import { resolveApiUrl } from './url';
import { getInventory } from './inventory';
import { createProduct, getProduct, updateProduct } from '../features/products/productApi';
import { getHistory, postMovement } from '../features/stock/stockApi';

afterEach(() => { vi.unstubAllEnvs(); vi.unstubAllGlobals(); });

describe('API URL resolution', () => {
  it.each(['', '   '])('keeps relative URLs for the Vite proxy: %s', base => {
    expect(resolveApiUrl('/api/inventory', base)).toBe('/api/inventory');
  });
  it('uses an unset environment variable as a relative URL', () => {
    vi.stubEnv('VITE_API_BASE_URL', undefined);
    expect(resolveApiUrl('/api/inventory')).toBe('/api/inventory');
  });
  it.each(['https://api.example', ' https://api.example/ ', 'https://api.example///'])('joins without duplicate slashes: %s', base => {
    expect(resolveApiUrl('/api/products/1', base)).toBe('https://api.example/api/products/1');
  });
  it.each(['invalid', '//api.example', 'ftp://api.example', 'https://user:pass@api.example', 'https://api.example/api', 'https://api.example/?key=value', 'https://api.example/#fragment'])('rejects invalid bases: %s', base => {
    expect(() => resolveApiUrl('/api/inventory', base)).toThrow();
  });
  it('routes every API operation through the configured origin', async () => {
    vi.stubEnv('VITE_API_BASE_URL', 'https://api.example/');
    const fetch = vi.fn().mockResolvedValue({ ok: true, json: async () => ({}) });
    vi.stubGlobal('fetch', fetch);
    const signal = new AbortController().signal;
    const draft = { name: 'Pen', sku: 'PEN', category: 'Office', unitPrice: '1.00', lowStockThreshold: '0', description: '' };
    await getInventory(signal);
    await getProduct(1, signal);
    await createProduct(draft);
    await updateProduct(1, draft);
    await getHistory(1, signal);
    await postMovement(1, 'StockIn', 1, '');
    expect(fetch.mock.calls.map(call => call[0])).toEqual([
      'https://api.example/api/inventory', 'https://api.example/api/products/1',
      'https://api.example/api/products', 'https://api.example/api/products/1',
      'https://api.example/api/products/1/movements', 'https://api.example/api/products/1/movements',
    ]);
  });
});
