import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import ProductDetailsPanel from './ProductDetailsPanel';

afterEach(() => vi.unstubAllGlobals());
const existing = { id: 7, name: 'Pen', sku: 'FIXED', category: 'Office', categoryKey: 'OFFICE', unitPriceCents: 125,
  lowStockThreshold: 5, description: 'original', quantity: 3, status: 'LowStock' };
const props = () => ({ id: 7, revision: 0, onClose: vi.fn(), onSaved: vi.fn(), onEditingChange: vi.fn() });

it.each([
  [0, '$0.00'], [125, '$1.25'], [9007199254740991, '$90,071,992,547,409.91'],
] as const)('renders the persisted price %s without losing cents', async (cents, expected) => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ ...existing, unitPriceCents: cents }) }));
  render(<ProductDetailsPanel {...props()} />);
  expect(await screen.findByText(expected)).toBeInTheDocument();
});

it('shows a loading state and then all persisted details', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => existing }));
  render(<ProductDetailsPanel {...props()} />);
  expect(screen.getByRole('status')).toHaveTextContent('Loading product details');
  expect(await screen.findByRole('heading', { name: 'Pen' })).toBeInTheDocument();
  for (const value of ['FIXED', 'Office', '$1.25', '3', 'Low Stock', '5', 'original']) expect(screen.getByText(value)).toBeInTheDocument();
});

it.each([404, 500])('handles read failure %s with sanitized retry', async status => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: false, status })
    .mockResolvedValueOnce({ ok: true, json: async () => existing });
  vi.stubGlobal('fetch', fetchMock);
  render(<ProductDetailsPanel {...props()} />);
  expect(await screen.findByRole('alert')).toHaveTextContent(status === 404 ? 'Product was not found' : 'could not be loaded');
  await userEvent.click(screen.getByRole('button', { name: 'Reload details' }));
  expect(await screen.findByRole('heading', { name: 'Pen' })).toBeInTheDocument();
});

it('cancels editing without writing and restores the detail view', async () => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => existing }); vi.stubGlobal('fetch', fetchMock);
  const callbacks = props(); render(<ProductDetailsPanel {...callbacks} />);
  await userEvent.click(await screen.findByRole('button', { name: 'Edit product' }));
  expect(callbacks.onEditingChange).toHaveBeenLastCalledWith(true);
  expect(screen.getByRole('button', { name: 'Close details' })).toBeDisabled();
  await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
  expect(callbacks.onEditingChange).toHaveBeenLastCalledWith(false);
  expect(screen.getByText('original')).toBeInTheDocument();
  expect(fetchMock).toHaveBeenCalledOnce();
});

it('reloads details after saving and reports a failed read without repeating the update', async () => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => existing })
    .mockResolvedValueOnce({ ok: true }).mockRejectedValueOnce(new Error('SECRET'))
    .mockResolvedValueOnce({ ok: true, json: async () => ({ ...existing, description: null }) });
  vi.stubGlobal('fetch', fetchMock);
  const callbacks = props(); render(<ProductDetailsPanel {...callbacks} />);
  await userEvent.click(await screen.findByRole('button', { name: 'Edit product' }));
  await userEvent.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('do not submit them again');
  expect(screen.getByRole('alert')).not.toHaveTextContent('SECRET');
  expect(callbacks.onSaved).toHaveBeenCalledOnce();
  await userEvent.click(screen.getByRole('button', { name: 'Reload details' }));
  expect(await screen.findByText('No description.')).toBeInTheDocument();
  expect(fetchMock.mock.calls.filter(([, options]) => options?.method === 'PUT')).toHaveLength(1);
});

it('aborts an obsolete read when the component unmounts', async () => {
  const fetchMock = vi.fn(() => new Promise(() => {})); vi.stubGlobal('fetch', fetchMock);
  const view = render(<ProductDetailsPanel {...props()} />);
  view.unmount();
  await waitFor(() => expect((fetchMock.mock.calls[0] as unknown as [string, { signal: AbortSignal }])[1].signal.aborted).toBe(true));
});

it('distinguishes a saved movement from a failed history refresh and retries only the read', async () => {
  let posted = false;
  let histories = 0;
  const fetchMock = vi.fn(async (url: string, options?: RequestInit) => {
    if (options?.method === 'POST') { posted = true; return { ok: true }; }
    if (url.endsWith('/movements')) {
      histories++;
      return histories === 1 ? { ok: false, status: 500 } : { ok: true, json: async () => [{ id: 1, productId: 7, type: 'StockIn', quantity: 1, postedAtUtc: '2026-11-10T12:00:00Z', note: 'Saved once' }] };
    }
    return { ok: true, json: async () => ({ ...existing, quantity: posted ? 4 : 3 }) };
  });
  vi.stubGlobal('fetch', fetchMock);
  const stockSaved = vi.fn(); render(<ProductDetailsPanel {...props()} onStockSaved={stockSaved} />);
  await userEvent.click(await screen.findByRole('button', { name: 'Stock In' }));
  await userEvent.type(screen.getByLabelText('Quantity'), '1');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock In' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('do not submit it again');
  expect(stockSaved).toHaveBeenCalledOnce();
  await userEvent.click(screen.getByRole('button', { name: 'Reload history' }));
  expect(await screen.findByText('Saved once')).toBeInTheDocument();
  expect(fetchMock.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1);
});

it('reports a detail refresh failure after confirmed movement success without opening another form', async () => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => existing })
    .mockResolvedValueOnce({ ok: true }).mockRejectedValueOnce(new Error('SECRET'));
  vi.stubGlobal('fetch', fetchMock);
  const stockSaved = vi.fn(); render(<ProductDetailsPanel {...props()} onStockSaved={stockSaved} />);
  await userEvent.click(await screen.findByRole('button', { name: 'Stock In' }));
  await userEvent.type(screen.getByLabelText('Quantity'), '1');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock In' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('do not submit them again');
  expect(stockSaved).toHaveBeenCalledOnce();
  expect(screen.queryByRole('button', { name: 'Post Stock In' })).not.toBeInTheDocument();
  expect(fetchMock.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1);
});
