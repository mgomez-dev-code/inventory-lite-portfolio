import { expect, it } from 'vitest';
import type { IRowNode } from 'ag-grid-community';
import type { InventoryProduct } from '../../../api/inventory';
import { compareNumbers, compareStatus, compareText, numberComparator, statusComparator, textComparator } from './comparators';

it('S2 uses fixed English case-insensitive alphabetical ordering', () => {
  expect(['bravo', 'Alpha', 'alpha', 'CHARLIE'].sort(compareText)).toEqual(['Alpha', 'alpha', 'bravo', 'CHARLIE']);
  expect(compareText('Office', 'office')).toBe(0);
  expect(['A2', 'a10'].sort(compareText)).toEqual(['a10', 'A2']);
  expect(compareText('cafe', 'café')).not.toBe(0);
});
it('S3 compares quantities and integer cents numerically, including exact large integers', () => {
  expect([100, 2, 10].sort(compareNumbers)).toEqual([2, 10, 100]);
  expect([10000, 200, 1000].sort(compareNumbers)).toEqual([200, 1000, 10000]);
  expect(compareNumbers(Number.MAX_SAFE_INTEGER, Number.MAX_SAFE_INTEGER - 1)).toBe(1);
});
it('S4 ranks Status by business order, not its label', () => {
  expect((['InStock', 'OutOfStock', 'LowStock'] as const).slice().sort(compareStatus)).toEqual(['OutOfStock', 'LowStock', 'InStock']);
});

function node(id: number) { return { data: { id } } as IRowNode<InventoryProduct>; }
it.each([false, true])('S7 keeps ascending product-ID ties when descending=%s', descending => {
  const direction = descending ? -1 : 1;
  expect(textComparator('Alpha', 'alpha', node(1), node(2), descending) * direction).toBeLessThan(0);
  expect(numberComparator(10, 10, node(1), node(2), descending) * direction).toBeLessThan(0);
  expect(statusComparator('LowStock', 'LowStock', node(1), node(2), descending) * direction).toBeLessThan(0);
});
it('does not invert primary comparisons inside the comparator', () => {
  expect(textComparator('a', 'b', node(2), node(1), true)).toBeLessThan(0);
  expect(numberComparator(2, 10, node(2), node(1), true)).toBeLessThan(0);
});
