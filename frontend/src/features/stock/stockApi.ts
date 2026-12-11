import { resolveApiUrl } from '../../api/url';
export type MovementType = 'StockIn' | 'StockOut';
export interface Movement { id: number; productId: number; type: MovementType; quantity: number; postedAtUtc: string; note: string | null }
export async function getHistory(productId: number, signal: AbortSignal): Promise<Movement[]> {
  const response = await fetch(resolveApiUrl(`/api/products/${productId}/movements`), { signal });
  if (!response.ok) throw new Error(response.status === 404 ? 'Product was not found.' : 'Movement history could not be loaded.');
  return response.json() as Promise<Movement[]>;
}

export type PostingOutcome = { kind: 'saved' } | { kind: 'rejected'; message: string; quantityError?: string } | { kind: 'uncertain' };
export async function postMovement(productId: number, type: MovementType, quantity: number, note: string): Promise<PostingOutcome> {
  try {
    const response = await fetch(resolveApiUrl(`/api/products/${productId}/movements`), {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ type, quantity, note: note.trim() || null }),
    });
    if (response.ok) return { kind: 'saved' };
    if (response.status === 400 || response.status === 409) {
      const problem = await response.json() as { title?: string; errors?: { quantity?: string[] } };
      return { kind: 'rejected', message: problem.title ?? 'Check the stock movement details.', quantityError: problem.errors?.quantity?.[0] };
    }
    if (response.status === 404) return { kind: 'rejected', message: 'Product was not found. Close this form and reload inventory.' };
    if (response.status === 503) return { kind: 'rejected', message: 'Inventory is busy. No movement was saved. Please try again shortly.' };
    return { kind: 'uncertain' };
  } catch { return { kind: 'uncertain' }; }
}

export function validateMovementQuantity(value: string, type: MovementType, available: number): string | undefined {
  if (!/^[0-9]+$/.test(value.trim()) || Number(value) < 1 || Number(value) > 2147483647)
    return 'Enter a positive whole-number quantity up to 2147483647.';
  if (type === 'StockOut' && Number(value) > available)
    return `Only ${available} units are currently available. Close the form and reload if stock has changed.`;
  return undefined;
}
