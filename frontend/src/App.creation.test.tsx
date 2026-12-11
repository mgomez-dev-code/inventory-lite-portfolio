import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import type { InventoryProduct } from './api/inventory';
import App from './App';

// Exercise orchestration here; Playwright verifies the actual Community grid.
vi.mock('./features/inventory/InventoryGrid', () => ({
  default: ({ products }: { products: InventoryProduct[] }) => <div>{products.length} table products</div>,
}));
afterEach(() => vi.unstubAllGlobals());
const empty = { products: [], summary: { totalProducts: 0, lowStockProducts: 0, outOfStockProducts: 0, distinctCategories: 0 } };
const saved = { products: [{ id: 1, name: 'Pen', sku: 'A', category: 'Office', categoryKey: 'OFFICE', unitPriceCents: 125, lowStockThreshold: 0, quantity: 0, status: 'OutOfStock' }],
  summary: { totalProducts: 1, lowStockProducts: 0, outOfStockProducts: 1, distinctCategories: 1 } };

async function save() {
  const user = userEvent.setup();
  await user.click(await screen.findByRole('button', { name: 'Add Product' }));
  await user.type(screen.getByLabelText(/^Name/), 'Pen');
  await user.type(screen.getByLabelText(/^SKU/), 'A');
  await user.type(screen.getByLabelText(/^Category/), 'Office');
  await user.type(screen.getByLabelText(/^Unit price/), '1.25');
  await user.type(screen.getByLabelText(/^Low-stock threshold/), '0');
  await user.click(screen.getByRole('button', { name: 'Save product' }));
}

it('refreshes saved inventory while preserving search and closes the completed form', async () => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => empty })
    .mockResolvedValueOnce({ ok: true }).mockResolvedValueOnce({ ok: true, json: async () => saved });
  vi.stubGlobal('fetch', fetchMock);
  render(<App />);
  await screen.findByText('Your inventory starts here');
  await userEvent.type(screen.getByLabelText('Search by name or SKU'), 'hammer');
  await save();
  expect(await screen.findByText('Product saved.')).toBeInTheDocument();
  expect(await screen.findByText('0 of 1 products')).toBeInTheDocument();
  expect(screen.getByLabelText('Search by name or SKU')).toHaveValue('hammer');
  expect(screen.queryByRole('button', { name: 'Save product' })).not.toBeInTheDocument();
  expect(within(screen.getByRole('region', { name: 'Inventory summary' })).getAllByText('1')).toHaveLength(3);
});

it('distinguishes saved-but-refresh-failed and retries only the inventory read', async () => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => empty })
    .mockResolvedValueOnce({ ok: true }).mockRejectedValueOnce(new Error('network'))
    .mockResolvedValueOnce({ ok: true, json: async () => saved });
  vi.stubGlobal('fetch', fetchMock);
  render(<App />);
  await save();
  expect(await screen.findByText('Product saved.')).toBeInTheDocument();
  expect(await screen.findByRole('alert')).toHaveTextContent('does not need to be submitted again');
  await userEvent.click(within(screen.getByRole('alert')).getByRole('button', { name: 'Reload inventory' }));
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument());
  expect(await screen.findByText('1 of 1 products')).toBeInTheDocument();
  expect(fetchMock.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1);
});
