import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import App from './App';

const empty = { products: [], summary: { totalProducts: 0, lowStockProducts: 0, outOfStockProducts: 0, distinctCategories: 0 } };
afterEach(() => vi.unstubAllGlobals());

describe('inventory shell', () => {
  it('shows loading without displaying invented metrics', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})));
    render(<App />);
    expect(screen.getByRole('status')).toHaveTextContent('Loading inventory');
    expect(screen.queryByRole('region', { name: 'Inventory summary' })).not.toBeInTheDocument();
  });

  it('shows four persisted zero counts and a useful empty catalog', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => empty }));
    render(<App />);
    const summary = await screen.findByRole('region', { name: 'Inventory summary' });
    expect(within(summary).getAllByText('0')).toHaveLength(4);
    expect(screen.getByText('Your inventory starts here')).toBeInTheDocument();
    expect(screen.getByText('Summary totals reflect your complete saved inventory.')).toBeInTheDocument();
  });

  it('displays server totals rather than hard-coded zeros', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ ...empty, summary: { totalProducts: 12, lowStockProducts: 3, outOfStockProducts: 2, distinctCategories: 4 } }) }));
    render(<App />);
    const summary = await screen.findByRole('region', { name: 'Inventory summary' });
    for (const value of ['12', '3', '2', '4']) expect(within(summary).getByText(value)).toBeInTheDocument();
  });

  it('sanitizes errors and supports keyboard retry', async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({ ok: false, status: 500 }).mockResolvedValueOnce({ ok: true, json: async () => empty });
    vi.stubGlobal('fetch', fetchMock);
    const user = userEvent.setup();
    render(<App />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Inventory is unavailable');
    screen.getByRole('button', { name: 'Try again' }).focus();
    await user.keyboard('{Enter}');
    expect(await screen.findByText('Your inventory starts here')).toBeInTheDocument();
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('handles network failure without exposing internal details', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('SECRET connection configuration')));
    render(<App />);
    expect(await screen.findByRole('alert')).not.toHaveTextContent('SECRET');
  });
});
