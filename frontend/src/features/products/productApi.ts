import { resolveApiUrl } from '../../api/url';
import type { ProductDraft } from './productValidation';
import type { InventoryProduct } from '../../api/inventory';

export interface ProductDetails extends InventoryProduct { description: string | null }

export class ProductReadError extends Error {
  constructor(public readonly missing: boolean) { super(missing ? 'Product was not found.' : 'Product details could not be loaded.'); }
}

export async function getProduct(id: number, signal: AbortSignal): Promise<ProductDetails> {
  const response = await fetch(resolveApiUrl(`/api/products/${id}`), { signal });
  if (!response.ok) throw new ProductReadError(response.status === 404);
  return response.json() as Promise<ProductDetails>;
}

export interface ProductProblem {
  title?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

export type CreateOutcome = { kind: 'created' } | { kind: 'rejected'; problem: ProductProblem }
  | { kind: 'uncertain' };

export async function createProduct(draft: ProductDraft): Promise<CreateOutcome> {
  return saveProduct(draft);
}

export async function updateProduct(id: number, draft: ProductDraft): Promise<CreateOutcome> {
  return saveProduct(draft, id);
}

async function saveProduct(draft: ProductDraft, id?: number): Promise<CreateOutcome> {
  try {
    const response = await fetch(resolveApiUrl(id === undefined ? '/api/products' : `/api/products/${id}`), {
      method: id === undefined ? 'POST' : 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        name: draft.name.trim(), ...(id === undefined ? { sku: draft.sku.trim() } : {}), category: draft.category.trim(),
        unitPrice: draft.unitPrice.trim(), lowStockThreshold: Number(draft.lowStockThreshold),
        description: draft.description.trim() || null,
      }),
    });
    if (response.ok) return { kind: 'created' };
    if (response.status === 400 || response.status === 409) {
      const body = await response.json() as ProductProblem;
      return { kind: 'rejected', problem: body };
    }
    if (response.status === 404) return { kind: 'rejected', problem: { code: 'product_not_found', title: 'Product was not found. Close this form and reload inventory.' } };
    // A known busy response guarantees no insertion; an unexpected failure may have committed.
    if (response.status === 503) return { kind: 'rejected', problem: { title: 'Inventory is busy. Please try again shortly.' } };
    return { kind: 'uncertain' };
  } catch {
    return { kind: 'uncertain' };
  }
}
