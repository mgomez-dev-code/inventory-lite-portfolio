import { resolveApiUrl } from './url';
export interface InventoryProduct {
  id: number;
  name: string;
  sku: string;
  category: string;
  categoryKey: string;
  unitPriceCents: number;
  lowStockThreshold: number;
  quantity: number;
  status: 'OutOfStock' | 'LowStock' | 'InStock';
}

export interface InventorySnapshot {
  products: InventoryProduct[];
  summary: {
    totalProducts: number;
    lowStockProducts: number;
    outOfStockProducts: number;
    distinctCategories: number;
  };
}

export async function getInventory(signal: AbortSignal): Promise<InventorySnapshot> {
  const response = await fetch(resolveApiUrl('/api/inventory'), { signal });
  // Do not surface server response bodies or configuration in the UI.
  if (!response.ok) throw new Error('Inventory could not be loaded. Please try again.');
  return response.json() as Promise<InventorySnapshot>;
}
