import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import MovementHistory from './MovementHistory';

afterEach(() => vi.unstubAllGlobals());
it('shows an informative empty history', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => [] }));
  render(<MovementHistory productId={7} />);
  expect(await screen.findByText('No movements recorded for this product.')).toBeInTheDocument();
});
it('renders server order, notes and local-time labels without edit/delete actions', async () => {
  const data = [{ id: 2, productId: 7, type: 'StockOut', quantity: 6, postedAtUtc: '2026-11-10T12:00:00Z', note: 'issue' },
    { id: 1, productId: 7, type: 'StockIn', quantity: 20, postedAtUtc: '2026-11-10T12:00:00Z', note: '<b>receipt</b>' }];
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => data }));
  render(<MovementHistory productId={7} />);
  const rows = await screen.findAllByRole('row');
  expect(within(rows[1]).getByText('Stock Out')).toBeInTheDocument();
  expect(within(rows[2]).getByText('<b>receipt</b>')).toBeInTheDocument();
  expect(screen.getByText(/Dates shown in your local time/)).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: /edit|delete/i })).not.toBeInTheDocument();
});
it('retries only a failed history read and warns against re-posting', async () => {
  const fetchMock = vi.fn().mockResolvedValueOnce({ ok: false, status: 500 }).mockResolvedValueOnce({ ok: true, json: async () => [] });
  vi.stubGlobal('fetch', fetchMock); render(<MovementHistory productId={7} />);
  expect(await screen.findByRole('alert')).toHaveTextContent('do not submit it again');
  await userEvent.click(screen.getByRole('button', { name: 'Reload history' }));
  expect(await screen.findByText('No movements recorded for this product.')).toBeInTheDocument();
  expect(fetchMock).toHaveBeenCalledTimes(2);
});
