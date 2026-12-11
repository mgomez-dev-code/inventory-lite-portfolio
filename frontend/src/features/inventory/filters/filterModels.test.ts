import { describe, expect, it } from 'vitest';
import type { InventoryProduct } from '../../../api/inventory';
import { categoryOptions, matchesInventoryFilters, parseRange, rangeMatches, selectionMatches, textMatches, type InventoryFilters } from './filterModels';

const product: InventoryProduct = { id: 1, name: 'Blue Pen', sku: 'ABC-1', category: 'Office', categoryKey: 'OFFICE', quantity: 3, lowStockThreshold: 5, status: 'LowStock', unitPriceCents: 125 };
describe('F1–F6 and F13 matching', () => {
  it('matches case-insensitive partial Product/SKU text independently', () => {
    expect(textMatches('Blue Pen', 'PEN')).toBe(true);
    expect(matchesInventoryFilters(product, { name: { filterType: 'text', type: 'contains', filter: 'blue' } })).toBe(true);
    expect(matchesInventoryFilters(product, { sku: { filterType: 'text', type: 'contains', filter: 'bc-' } })).toBe(true);
    expect(matchesInventoryFilters(product, { name: { filterType: 'text', type: 'contains', filter: 'abc' } })).toBe(false);
  });
  it('uses OR within selections and treats no selection as unrestricted', () => {
    expect(selectionMatches('OFFICE', { values: ['TOOLS', 'OFFICE'] })).toBe(true);
    expect(selectionMatches('OFFICE', { values: ['TOOLS'] })).toBe(false);
    expect(selectionMatches('LowStock', { values: ['LowStock', 'OutOfStock'] })).toBe(true);
    expect(selectionMatches('InStock', { values: ['LowStock', 'OutOfStock'] })).toBe(false);
    expect(selectionMatches('InStock', { values: [] })).toBe(true);
  });
  it.each([0, 1, 5, 6])('compares inclusive stock bounds for %s', value => {
    expect(rangeMatches(value, { min: 1, max: 5 })).toBe(value === 1 || value === 5);
  });
  it('compares integer cents with inclusive optional bounds', () => {
    expect(rangeMatches(125, { min: 125, max: 250 })).toBe(true);
    expect(rangeMatches(250, { min: 125, max: 250 })).toBe(true);
    expect(rangeMatches(124, { min: 125 })).toBe(false);
    expect(rangeMatches(251, { max: 250 })).toBe(false);
    expect(rangeMatches(0, null)).toBe(true);
  });
  it('requires all six column conditions AND name-or-SKU global search', () => {
    const filters: InventoryFilters = { name: { filterType: 'text', type: 'contains', filter: 'pen' }, sku: { filterType: 'text', type: 'contains', filter: 'bc' },
      category: { values: ['OFFICE', 'TOOLS'] }, status: { values: ['LowStock', 'OutOfStock'] }, quantity: { min: 1, max: 5 }, unitPriceCents: { min: 125, max: 250 } };
    expect(matchesInventoryFilters(product, filters, 'abc')).toBe(true);
    expect(matchesInventoryFilters(product, filters, 'Office')).toBe(false);
    expect(matchesInventoryFilters(product, { ...filters, quantity: { min: 4 } }, 'abc')).toBe(false);
  });
  it('reevaluates mutations without changing models', () => {
    const filters: InventoryFilters = { status: { values: ['LowStock'] }, quantity: { min: 1, max: 5 } };
    const before = JSON.stringify(filters);
    expect(matchesInventoryFilters(product, filters)).toBe(true);
    expect(matchesInventoryFilters({ ...product, quantity: 6, status: 'InStock' }, filters)).toBe(false);
    expect(JSON.stringify(filters)).toBe(before);
  });
});

describe('F4/F5/F10 range parsing', () => {
  it('supports blank, zero, minimum-only, maximum-only and inclusive equal bounds', () => {
    expect(parseRange('', '', false)).toEqual({ model: null });
    expect(parseRange('0', '', false)).toEqual({ model: { min: 0, max: undefined } });
    expect(parseRange('', '5', false)).toEqual({ model: { min: undefined, max: 5 } });
    expect(parseRange('5', '5', false)).toEqual({ model: { min: 5, max: 5 } });
    expect(parseRange('1.25', '2.50', true)).toEqual({ model: { min: 125, max: 250 } });
    expect(parseRange('0.00', '', true).model?.min).toBe(0);
  });
  it.each(['-1', '1.5', '1e2', 'NaN', 'Infinity', '9007199254740992'])('rejects invalid Stock bound %j', value => {
    expect(parseRange(value, '', false).error).toBeDefined();
    expect(parseRange('', value, false).error).toBeDefined();
  });
  it.each(['-1', '1.001', '1.000', '1e2', 'NaN', '1,25', '90071992547409.92'])('rejects invalid Price bound %j', value => {
    expect(parseRange(value, '', true).error).toBeDefined();
    expect(parseRange('', value, true).error).toBeDefined();
  });
  it('rejects reversed ranges and accepts exact upper safe-integer boundaries', () => {
    expect(parseRange('6', '1', false).error).toContain('Minimum must not exceed maximum');
    expect(parseRange('2.50', '1.25', true).error).toBeDefined();
    expect(parseRange('9007199254740991', '', false).model?.min).toBe(Number.MAX_SAFE_INTEGER);
    expect(parseRange('90071992547409.91', '', true).model?.min).toBe(Number.MAX_SAFE_INTEGER);
  });
});
it('F2 builds complete, deterministic category choices from normalized keys', () => {
  const rows = [product, { ...product, id: 2, category: 'office' }, { ...product, id: 3, category: 'Tools', categoryKey: 'TOOLS' }];
  expect(categoryOptions(rows)).toEqual([{ value: 'OFFICE', label: 'Office' }, { value: 'TOOLS', label: 'Tools' }]);
  expect(categoryOptions([...rows].reverse())).toEqual(categoryOptions(rows));
});
