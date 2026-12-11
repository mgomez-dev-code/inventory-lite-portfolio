import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { InventoryProduct } from '../../api/inventory';
import InventoryGrid from './InventoryGrid';

// jsdom has no layout engine. Supply dimensions only; render and exercise the real Community grid.
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(1100);
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(500);
  vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(1100);
  vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockReturnValue(500);
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockReturnValue({ x: 0, y: 0, width: 1100, height: 500, top: 0, left: 0, right: 1100, bottom: 500, toJSON() {} });
});
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

const products: InventoryProduct[] = [
  { id: 1, name: 'bravo', sku: 'b', category: 'zeta', categoryKey: 'ZETA', quantity: 10, unitPriceCents: 1000, lowStockThreshold: 0, status: 'InStock' },
  { id: 2, name: 'Alpha', sku: 'A', category: 'alpha', categoryKey: 'ALPHA', quantity: 2, unitPriceCents: 200, lowStockThreshold: 5, status: 'LowStock' },
  { id: 3, name: 'alpha', sku: 'a', category: 'ALPHA', categoryKey: 'ALPHA', quantity: 100, unitPriceCents: 10000, lowStockThreshold: 0, status: 'InStock' },
];
const props = { search: '', filters: {}, resets: {}, onFiltersChange: vi.fn(), onSelect: vi.fn(), selectionDisabled: false };
function ids(container: HTMLElement) { return Array.from(container.querySelectorAll('.ag-row'), row => Number(row.getAttribute('row-id'))); }

it('S1/S2/S5/S7: actual grid text headers cycle with stable ties and single-column sorting', async () => {
  const view = render(<InventoryGrid {...props} products={products} />);
  const user = userEvent.setup();
  await waitFor(() => expect(ids(view.container)).toEqual([1, 2, 3]));
  const orders = [
    ['Product', [2, 3, 1], [1, 2, 3]], ['SKU', [2, 3, 1], [1, 2, 3]],
  ] as const;
  for (const [name, ascending, descending] of orders) {
    const header = screen.getByRole('columnheader', { name });
    await user.click(within(header).getByText(name)); await waitFor(() => expect(ids(view.container)).toEqual(ascending));
    expect(header).toHaveAttribute('aria-sort', 'ascending');
    await user.click(within(header).getByText(name)); await waitFor(() => expect(ids(view.container)).toEqual(descending));
    expect(header).toHaveAttribute('aria-sort', 'descending');
    await user.click(within(header).getByText(name)); await waitFor(() => expect(ids(view.container)).toEqual([1, 2, 3]));
    expect(header).toHaveAttribute('aria-sort', 'none');
  }
  await user.click(within(screen.getByRole('columnheader', { name: 'Product' })).getByText('Product'));
  await user.keyboard('{Shift>}'); await user.click(within(screen.getByRole('columnheader', { name: 'SKU' })).getByText('SKU')); await user.keyboard('{/Shift}');
  expect(screen.getByRole('columnheader', { name: 'Product' })).toHaveAttribute('aria-sort', 'none');
  expect(screen.getByRole('columnheader', { name: 'SKU' })).toHaveAttribute('aria-sort', 'ascending');
});

it('S8/S9: actual grid keeps descending sort after filtered data refresh and clearing filters', async () => {
  const rows = products.map(product => product.id === 3 ? { ...product, name: 'Zulu', status: 'LowStock' as const, lowStockThreshold: 200 } : product);
  const filters = { status: { values: ['LowStock'] } };
  const view = render(<InventoryGrid {...props} filters={filters} products={rows} />);
  const user = userEvent.setup();
  await waitFor(() => expect(ids(view.container)).toEqual([2, 3]));
  const header = screen.getByRole('columnheader', { name: 'Product' });
  await user.click(within(header).getByText('Product')); await user.click(within(header).getByText('Product'));
  await waitFor(() => expect(ids(view.container)).toEqual([3, 2]));
  const refreshed = rows.map(product => product.id === 2 ? { ...product, name: 'zzzz' } : product);
  view.rerender(<InventoryGrid {...props} filters={filters} products={refreshed} />);
  await waitFor(() => expect(ids(view.container)).toEqual([2, 3]));
  expect(header).toHaveAttribute('aria-sort', 'descending');
  view.rerender(<InventoryGrid {...props} products={refreshed} />);
  await waitFor(() => expect(ids(view.container)).toEqual([2, 3, 1]));
  expect(header).toHaveAttribute('aria-sort', 'descending');
  await user.click(within(header).getByText('Product')); await waitFor(() => expect(ids(view.container)).toEqual([1, 2, 3]));
});
