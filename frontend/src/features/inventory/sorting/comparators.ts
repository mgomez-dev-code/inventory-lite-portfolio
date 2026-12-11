import type { IRowNode } from 'ag-grid-community';
import type { InventoryProduct } from '../../../api/inventory';

// Ignore letter case while retaining accent distinctions; SKU digits stay alphabetical.
const english = new Intl.Collator('en', { usage: 'sort', sensitivity: 'accent', numeric: false });
export function compareText(left: string | null | undefined, right: string | null | undefined): number {
  return english.compare(left ?? '', right ?? '');
}
export function compareNumbers(left: number | null | undefined, right: number | null | undefined): number {
  return (left ?? 0) - (right ?? 0);
}
const statusRank: Record<InventoryProduct['status'], number> = { OutOfStock: 0, LowStock: 1, InStock: 2 };
export function compareStatus(left: InventoryProduct['status'], right: InventoryProduct['status']): number {
  return statusRank[left] - statusRank[right];
}

export function withStableProductId<T>(compare: (left: T, right: T) => number) {
  return (left: T, right: T, nodeA: IRowNode<InventoryProduct>, nodeB: IRowNode<InventoryProduct>, descending: boolean): number => {
    const primary = compare(left, right);
    if (primary !== 0) return primary; // AG Grid applies the requested direction to primary values.
    const byId = (nodeA.data?.id ?? 0) - (nodeB.data?.id ?? 0);
    // Compensate only the tie-breaker so the grid's descending inversion leaves IDs ascending.
    return descending ? -byId : byId;
  };
}

export const textComparator = withStableProductId(compareText);
export const numberComparator = withStableProductId(compareNumbers);
export const statusComparator = withStableProductId(compareStatus);
