import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import StockMovementForm from './StockMovementForm';

afterEach(() => vi.unstubAllGlobals());
const props = () => ({ productId: 7, type: 'StockIn' as const, available: 0, onSaved: vi.fn(), onCancel: vi.fn() });

it('validates whole-number quantities and excessive issues before posting', async () => {
  const fetchMock = vi.fn(); vi.stubGlobal('fetch', fetchMock);
  render(<StockMovementForm {...props()} type="StockOut" available={14} />);
  await userEvent.type(screen.getByLabelText('Quantity'), '15');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock Out' }));
  expect(screen.getByLabelText('Quantity')).toHaveAccessibleDescription(/14 units/);
  expect(fetchMock).not.toHaveBeenCalled();
});

it('posts successfully and disables actions while pending', async () => {
  let finish!: (value: { ok: boolean }) => void;
  const fetchMock = vi.fn(() => new Promise(resolve => { finish = resolve; })); vi.stubGlobal('fetch', fetchMock);
  const callbacks = props(); render(<StockMovementForm {...callbacks} />);
  await userEvent.type(screen.getByLabelText('Quantity'), '20');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock In' }));
  expect(screen.getByRole('button', { name: 'Posting…' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Cancel movement' })).toBeDisabled();
  finish({ ok: true });
  await waitFor(() => expect(callbacks.onSaved).toHaveBeenCalledOnce());
  expect(fetchMock).toHaveBeenCalledOnce();
});

it('retains values after a concurrent insufficient-stock response', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 409, json: async () => ({ title: 'Insufficient stock.', errors: { quantity: ['Only 4 units remain.'] } }) }));
  render(<StockMovementForm {...props()} type="StockOut" available={10} />);
  await userEvent.type(screen.getByLabelText('Quantity'), '6');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock Out' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Insufficient stock');
  expect(screen.getByLabelText('Quantity')).toHaveValue('6');
  expect(screen.getByLabelText('Quantity')).toHaveAccessibleDescription('Only 4 units remain.');
});

it('never retries an uncertain POST and requires checking inventory/history', async () => {
  const fetchMock = vi.fn().mockRejectedValue(new Error('SECRET')); vi.stubGlobal('fetch', fetchMock);
  const callbacks = props(); render(<StockMovementForm {...callbacks} />);
  await userEvent.type(screen.getByLabelText('Quantity'), '1');
  await userEvent.click(screen.getByRole('button', { name: 'Post Stock In' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('could not confirm');
  expect(screen.getByRole('alert')).not.toHaveTextContent('SECRET');
  expect(screen.getByRole('button', { name: 'Post Stock In' })).toBeDisabled();
  await userEvent.click(screen.getByRole('button', { name: 'Close movement form' }));
  expect(callbacks.onCancel).toHaveBeenCalledOnce(); expect(callbacks.onSaved).not.toHaveBeenCalled();
  expect(fetchMock).toHaveBeenCalledOnce();
});
