import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import ProductForm from './ProductForm';

afterEach(() => vi.unstubAllGlobals());
async function fillValid() {
  const user = userEvent.setup();
  await user.type(screen.getByLabelText(/^Name/), ' Pen ');
  await user.type(screen.getByLabelText(/^SKU/), ' abc ');
  await user.type(screen.getByLabelText(/^Category/), ' Office ');
  await user.type(screen.getByLabelText(/^Unit price/), '0');
  await user.type(screen.getByLabelText(/^Low-stock/), '0');
  return user;
}

it('reports required fields and keeps invalid data out of the API', async () => {
  const fetchMock = vi.fn(); vi.stubGlobal('fetch', fetchMock);
  render(<ProductForm onCreated={vi.fn()} onCancel={vi.fn()} />);
  await userEvent.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Check the highlighted');
  expect(screen.getByLabelText(/^Name/)).toHaveAttribute('aria-invalid', 'true');
  expect(fetchMock).not.toHaveBeenCalled();
});

it('posts trimmed data once and announces confirmed success through its parent', async () => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: true }); vi.stubGlobal('fetch', fetchMock);
  const created = vi.fn(); render(<ProductForm onCreated={created} onCancel={vi.fn()} />);
  const user = await fillValid();
  await user.click(screen.getByRole('button', { name: 'Save product' }));
  await waitFor(() => expect(created).toHaveBeenCalledOnce());
  expect(fetchMock).toHaveBeenCalledOnce();
  expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ name: 'Pen', sku: 'abc', category: 'Office', unitPrice: '0', lowStockThreshold: 0, description: null });
});

it('preserves values and associates duplicate SKU feedback with the field', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 409, json: async () => ({ title: 'A product with this SKU already exists.', errors: { sku: ['Choose a unique SKU.'] } }) }));
  const created = vi.fn(); render(<ProductForm onCreated={created} onCancel={vi.fn()} />);
  const user = await fillValid(); await user.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('already exists');
  expect(screen.getByLabelText(/^SKU/)).toHaveAccessibleDescription('Choose a unique SKU.');
  expect(screen.getByLabelText(/^Name/)).toHaveValue(' Pen ');
  expect(created).not.toHaveBeenCalled();
});

it('disables pending submissions and cancellation', async () => {
  vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})));
  render(<ProductForm onCreated={vi.fn()} onCancel={vi.fn()} />);
  const user = await fillValid(); await user.click(screen.getByRole('button', { name: 'Save product' }));
  expect(screen.getByRole('button', { name: 'Saving…' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Cancel' })).toBeDisabled();
});

it('does not retry an uncertain save or expose network details', async () => {
  const fetchMock = vi.fn().mockRejectedValue(new Error('SECRET connection')); vi.stubGlobal('fetch', fetchMock);
  render(<ProductForm onCreated={vi.fn()} onCancel={vi.fn()} />);
  const user = await fillValid(); await user.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('could not confirm');
  expect(screen.getByRole('alert')).not.toHaveTextContent('SECRET');
  expect(screen.getByRole('button', { name: 'Save product' })).toBeDisabled();
  expect(fetchMock).toHaveBeenCalledOnce();
});

it('supports cancellation without saving', async () => {
  const cancel = vi.fn(); render(<ProductForm onCreated={vi.fn()} onCancel={cancel} />);
  await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
  expect(cancel).toHaveBeenCalledOnce();
});

const existing = { id: 7, name: 'Pen', sku: 'FIXED', category: 'Office', categoryKey: 'OFFICE', unitPriceCents: 125,
  lowStockThreshold: 5, description: 'original', quantity: 3, status: 'LowStock' as const };

it.each(['create', 'edit'] as const)('QA-UX-001: %s restricts typed price characters and decimal precision', async mode => {
  render(<ProductForm product={mode === 'edit' ? existing : undefined} onCreated={vi.fn()} onCancel={vi.fn()} />);
  const user = userEvent.setup();
  const price = screen.getByLabelText(/^Unit price/);
  await user.clear(price);
  await user.type(price, '12aB.3c4d5');
  expect(price).toHaveValue('12.34');
  await user.clear(price);
  await user.type(price, '-1e+2,$');
  expect(price).toHaveValue('12');
  await user.clear(price);
  await user.type(price, '0.');
  expect(price).toHaveValue('0.');
  await user.type(price, '05');
  expect(price).toHaveValue('0.05');
});

it.each(['create', 'edit'] as const)('QA-UX-001: %s rejects invalid paste and preserves clearing and selection replacement', async mode => {
  render(<ProductForm product={mode === 'edit' ? existing : undefined} onCreated={vi.fn()} onCancel={vi.fn()} />);
  const user = userEvent.setup();
  const price = screen.getByLabelText<HTMLInputElement>(/^Unit price/);
  await user.clear(price); await user.paste('12.34');
  expect(price).toHaveValue('12.34');
  for (const pasted of ['abc', '1a.25', '1.234', '-1', '1e2', '$1.25', '1,000.00']) {
    price.setSelectionRange(0, price.value.length);
    await user.paste(pasted);
    expect(price).toHaveValue('12.34');
    expect(price.selectionStart).toBe(0);
    expect(price.selectionEnd).toBe(5);
  }
  await user.paste('0.50');
  expect(price).toHaveValue('0.50');
  price.setSelectionRange(0, 1); await user.paste('25');
  expect(price).toHaveValue('25.50');
  await user.clear(price);
  expect(price).toHaveValue('');
});

it.each(['create', 'edit'] as const)('QA-UX-001: %s retains final price validation and submits the exact maximum', async mode => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: true }); vi.stubGlobal('fetch', fetchMock);
  const saved = vi.fn();
  render(<ProductForm product={mode === 'edit' ? existing : undefined} onCreated={saved} onCancel={vi.fn()} />);
  const user = mode === 'create' ? await fillValid() : userEvent.setup();
  const price = screen.getByLabelText(/^Unit price/);
  for (const draft of ['', '12.', '90071992547409.92']) {
    await user.clear(price);
    if (draft) await user.type(price, draft);
    await user.click(screen.getByRole('button', { name: 'Save product' }));
    expect(price).toHaveAttribute('aria-invalid', 'true');
    expect(fetchMock).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole('alert')).toHaveFocus());
  }
  await user.clear(price); await user.paste('90071992547409.91');
  expect(price).toHaveValue('90071992547409.91');
  await user.click(screen.getByRole('button', { name: 'Save product' }));
  await waitFor(() => expect(saved).toHaveBeenCalledOnce());
  expect(JSON.parse(fetchMock.mock.calls[0][1].body).unitPrice).toBe('90071992547409.91');
  expect(fetchMock.mock.calls[0][1].method).toBe(mode === 'edit' ? 'PUT' : 'POST');
});

it('prefills edits, keeps SKU read-only and never sends SKU, identity or quantity', async () => {
  const fetchMock = vi.fn().mockResolvedValue({ ok: true }); vi.stubGlobal('fetch', fetchMock);
  const saved = vi.fn(); render(<ProductForm product={existing} onCreated={saved} onCancel={vi.fn()} />);
  expect(screen.getByRole('heading', { name: 'Edit product' })).toBeInTheDocument();
  expect(screen.getByLabelText(/^SKU/)).toHaveAttribute('readonly');
  expect(screen.getByLabelText(/^SKU/)).toHaveValue('FIXED');
  expect(screen.getByLabelText(/^Unit price/)).toHaveValue('1.25');
  expect(screen.queryByLabelText('Stock quantity')).not.toBeInTheDocument();
  const user = userEvent.setup();
  await user.clear(screen.getByLabelText(/^Name/)); await user.type(screen.getByLabelText(/^Name/), ' Updated ');
  await user.clear(screen.getByLabelText('Description (optional)'));
  await user.click(screen.getByRole('button', { name: 'Save product' }));
  await waitFor(() => expect(saved).toHaveBeenCalledOnce());
  expect(fetchMock.mock.calls[0][0]).toBe('/api/products/7');
  expect(fetchMock.mock.calls[0][1].method).toBe('PUT');
  expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ name: 'Updated', category: 'Office', unitPrice: '1.25', lowStockThreshold: 5, description: null });
});

it('retains edit values after a missing-product response', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404 }));
  const saved = vi.fn(); render(<ProductForm product={existing} onCreated={saved} onCancel={vi.fn()} />);
  await userEvent.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Product was not found');
  expect(screen.getByLabelText(/^Name/)).toHaveValue('Pen');
  expect(saved).not.toHaveBeenCalled();
});

it('retains edit values and permits correction after a known busy response', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 503 }));
  render(<ProductForm product={existing} onCreated={vi.fn()} onCancel={vi.fn()} />);
  await userEvent.click(screen.getByRole('button', { name: 'Save product' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Inventory is busy');
  expect(screen.getByRole('button', { name: 'Save product' })).toBeEnabled();
  expect(screen.getByLabelText(/^Unit price/)).toHaveValue('1.25');
});
