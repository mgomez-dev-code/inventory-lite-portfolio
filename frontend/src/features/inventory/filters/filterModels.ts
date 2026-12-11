import type { InventoryProduct } from '../../../api/inventory';
import { matchesProductSearch } from '../search';

export const filterKeys = ['name', 'sku', 'category', 'status', 'quantity', 'unitPriceCents'] as const;
export type FilterKey = typeof filterKeys[number];
export interface TextModel { filterType: 'text'; type: 'contains'; filter: string }
export interface SelectionModel { values: string[] }
export interface RangeModel { min?: number; max?: number }
export interface InventoryFilters {
  name?: TextModel; sku?: TextModel; category?: SelectionModel; status?: SelectionModel;
  quantity?: RangeModel; unitPriceCents?: RangeModel;
}
export type FilterResets = Partial<Record<FilterKey, number>>;
export interface FilterOption { value: string; label: string }
export const columnLabels: Record<FilterKey, string> = { name: 'Product', sku: 'SKU', category: 'Category', status: 'Status', quantity: 'Stock', unitPriceCents: 'Price' };
export const statusOptions: FilterOption[] = [
  { value: 'InStock', label: 'In Stock' }, { value: 'LowStock', label: 'Low Stock' }, { value: 'OutOfStock', label: 'Out of Stock' },
];

export function textMatches(value: string, query: string): boolean { return value.toUpperCase().includes(query.trim().toUpperCase()); }
export function selectionMatches(value: string, model?: SelectionModel | null): boolean { return !model?.values.length || model.values.includes(value); }
export function rangeMatches(value: number, model?: RangeModel | null): boolean { return !model || (model.min === undefined || value >= model.min) && (model.max === undefined || value <= model.max); }
export function matchesInventoryFilters(product: InventoryProduct, filters: InventoryFilters, search = ''): boolean {
  return matchesProductSearch(product, search)
    && textMatches(product.name, filters.name?.filter ?? '') && textMatches(product.sku, filters.sku?.filter ?? '')
    && selectionMatches(product.categoryKey, filters.category) && selectionMatches(product.status, filters.status)
    && rangeMatches(product.quantity, filters.quantity) && rangeMatches(product.unitPriceCents, filters.unitPriceCents);
}
export function sameFilters(left: InventoryFilters, right: InventoryFilters): boolean {
  return filterKeys.every(key => JSON.stringify(left[key] ?? null) === JSON.stringify(right[key] ?? null));
}
export function categoryOptions(products: InventoryProduct[]): FilterOption[] {
  const labels = new Map<string, string>();
  // Binary display-text ordering gives a stable representative for case-equivalent categories.
  for (const product of [...products].sort((a, b) => a.category < b.category ? -1 : a.category > b.category ? 1 : 0))
    if (!labels.has(product.categoryKey)) labels.set(product.categoryKey, product.category);
  return Array.from(labels, ([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label, 'en'));
}
export function centsText(value: number): string { return `${BigInt(value) / 100n}.${String(BigInt(value) % 100n).padStart(2, '0')}`; }

export function parseRange(minimum: string, maximum: string, price: boolean): { model: RangeModel | null; error?: string } {
  function parse(text: string): number | undefined {
    if (!text.trim()) return undefined;
    const value = text.trim();
    if (!(price ? /^[0-9]+(?:\.[0-9]{1,2})?$/ : /^[0-9]+$/).test(value)) throw new Error('format');
    const [whole, fraction = ''] = value.split('.');
    const integer = price ? BigInt(whole) * 100n + BigInt(fraction.padEnd(2, '0')) : BigInt(whole);
    if (integer > BigInt(Number.MAX_SAFE_INTEGER)) throw new Error('range');
    return Number(integer);
  }
  try {
    const min = parse(minimum), max = parse(maximum);
    if (min !== undefined && max !== undefined && min > max)
      return { model: null, error: 'Minimum must not exceed maximum. The draft was not applied.' };
    return { model: min === undefined && max === undefined ? null : { min, max } };
  } catch {
    return { model: null, error: price
      ? 'Enter non-negative USD amounts with at most two decimal places, up to 90071992547409.91. The draft was not applied.'
      : 'Enter non-negative whole numbers up to 9007199254740991. The draft was not applied.' };
  }
}

export function describeFilter(key: FilterKey, filters: InventoryFilters, categories: FilterOption[]): string {
  if (key === 'name' || key === 'sku') return `contains “${filters[key]?.filter ?? ''}”`;
  if (key === 'category' || key === 'status') {
    const options = key === 'category' ? categories : statusOptions;
    return filters[key]?.values.map(value => options.find(option => option.value === value)?.label ?? value).join(' or ') ?? '';
  }
  const model = filters[key];
  const format = (value: number) => key === 'unitPriceCents' ? `$${centsText(value)}` : String(value);
  return `${model?.min === undefined ? 'Any' : format(model.min)} to ${model?.max === undefined ? 'Any' : format(model.max)}`;
}
