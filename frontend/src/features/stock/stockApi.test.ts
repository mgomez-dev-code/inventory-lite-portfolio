import { afterEach, expect, it, vi } from 'vitest';
import { postMovement, validateMovementQuantity } from './stockApi';

afterEach(() => vi.unstubAllGlobals());
it.each(['', '0', '-1', '1.5', 'NaN', '1e2', '2147483648'])('rejects invalid quantity %j', value => {
  expect(validateMovementQuantity(value, 'StockIn', 0)).toBeDefined();
});
it('accepts a positive receipt, an exact issue, and rejects excess issue', () => {
  expect(validateMovementQuantity('20', 'StockIn', 0)).toBeUndefined();
  expect(validateMovementQuantity('14', 'StockOut', 14)).toBeUndefined();
  expect(validateMovementQuantity('15', 'StockOut', 14)).toContain('14 units');
});
it('posts only movement fields and a trimmed optional note', async () => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: true }); vi.stubGlobal('fetch', fetchMock);
  expect(await postMovement(7, 'StockIn', 20, ' receipt ')).toEqual({ kind: 'saved' });
  expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ type: 'StockIn', quantity: 20, note: 'receipt' });
});
it.each([404, 503])('recognizes confirmed failure %s', async status => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status }));
  expect((await postMovement(7, 'StockIn', 1, '')).kind).toBe('rejected');
});
it('treats unexpected server failures as uncertain without exposing their bodies', async () => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: false, status: 500, text: async () => 'SECRET' });
  vi.stubGlobal('fetch', fetchMock);
  expect(await postMovement(7, 'StockIn', 1, '')).toEqual({ kind: 'uncertain' });
  expect(fetchMock).toHaveBeenCalledOnce();
});
