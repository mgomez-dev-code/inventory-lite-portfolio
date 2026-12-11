import type { InventoryProduct } from '../../api/inventory';

export function matchesProductSearch(product: Pick<InventoryProduct, 'name' | 'sku'>, search: string): boolean {
  const query = search.trim().toUpperCase();
  return !query || product.name.toUpperCase().includes(query) || product.sku.toUpperCase().includes(query);
}
