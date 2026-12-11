import { useState } from 'react';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it, vi } from 'vitest';
import { MultiSelectEditor } from './MultiSelectFilter';
import { RangeEditor } from './RangeFilter';
import ActiveFilters from './ActiveFilters';
import { statusOptions, type SelectionModel } from './filterModels';

it('F3/F14 provides labeled keyboard-operable multi-selection and independent clearing', async () => {
  const changed = vi.fn();
  function Harness() {
    const [model, setModel] = useState<SelectionModel | null>(null);
    return <MultiSelectEditor label="Status" options={statusOptions} model={model} onModelChange={next => { setModel(next); changed(next); }} />;
  }
  render(<Harness />);
  const user = userEvent.setup();
  screen.getByRole('checkbox', { name: 'Low Stock' }).focus();
  await user.keyboard(' ');
  await user.click(screen.getByRole('checkbox', { name: 'Out of Stock' }));
  expect(changed).toHaveBeenLastCalledWith({ values: ['LowStock', 'OutOfStock'] });
  expect(screen.getByRole('group', { name: 'Status filter' })).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Clear Status filter' }));
  expect(changed).toHaveBeenLastCalledWith(null);
  expect(screen.getByRole('checkbox', { name: 'Low Stock' })).not.toBeChecked();
});

it('F2 keeps a vanished selected category clearable after a mutation', () => {
  render(<MultiSelectEditor label="Category" options={[{ value: 'TOOLS', label: 'Tools' }]} model={{ values: ['OFFICE'] }} onModelChange={vi.fn()} />);
  expect(screen.getByRole('checkbox', { name: 'OFFICE (no products)' })).toBeChecked();
});

it('F10 retains invalid drafts without publishing them, then applies a correction', async () => {
  const changed = vi.fn();
  render(<RangeEditor label="Stock" model={{ min: 1, max: 5 }} onModelChange={changed} />);
  const user = userEvent.setup();
  await user.clear(screen.getByLabelText('Stock minimum')); await user.type(screen.getByLabelText('Stock minimum'), '6');
  await user.click(screen.getByRole('button', { name: 'Apply Stock range' }));
  expect(screen.getByRole('alert')).toHaveTextContent('draft was not applied');
  expect(screen.getByLabelText('Stock minimum')).toHaveValue('6');
  expect(screen.getByLabelText('Stock minimum')).toHaveAttribute('aria-invalid', 'true');
  expect(changed).not.toHaveBeenCalled();
  await user.clear(screen.getByLabelText('Stock minimum')); await user.type(screen.getByLabelText('Stock minimum'), '2');
  screen.getByLabelText('Stock maximum').focus(); await user.keyboard('{Enter}');
  expect(changed).toHaveBeenLastCalledWith({ min: 2, max: 5 });
});

it('F5 validates USD precision and publishes integer-cent bounds', async () => {
  const changed = vi.fn(); render(<RangeEditor label="Price" price model={null} onModelChange={changed} />);
  const user = userEvent.setup();
  await user.type(screen.getByLabelText('Price minimum'), '1.001');
  await user.click(screen.getByRole('button', { name: 'Apply Price range' }));
  expect(screen.getByRole('alert')).toHaveTextContent('two decimal places');
  expect(changed).not.toHaveBeenCalled();
  await user.clear(screen.getByLabelText('Price minimum')); await user.type(screen.getByLabelText('Price minimum'), '1.25');
  await user.type(screen.getByLabelText('Price maximum'), '2.50');
  await user.click(screen.getByRole('button', { name: 'Apply Price range' }));
  expect(changed).toHaveBeenLastCalledWith({ min: 125, max: 250 });
});

it('F7/F8 clears a range and resets invalid unapplied drafts even when no model is active', async () => {
  const changed = vi.fn();
  const view = render(<RangeEditor label="Stock" model={null} onModelChange={changed} resetVersion={0} />);
  await userEvent.type(screen.getByLabelText('Stock minimum'), '-1');
  await userEvent.click(screen.getByRole('button', { name: 'Apply Stock range' }));
  expect(screen.getByRole('alert')).toBeInTheDocument();
  view.rerender(<RangeEditor label="Stock" model={null} onModelChange={changed} resetVersion={1} />);
  expect(screen.getByLabelText('Stock minimum')).toHaveValue('');
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  await userEvent.type(screen.getByLabelText('Stock maximum'), '5');
  await userEvent.click(screen.getByRole('button', { name: 'Clear Stock filter' }));
  expect(changed).toHaveBeenLastCalledWith(null);
  expect(screen.getByLabelText('Stock maximum')).toHaveValue('');
});

it('shows only applied criteria with labeled individual clearing', async () => {
  const clear = vi.fn(), search = vi.fn();
  render(<ActiveFilters filters={{ status: { values: ['LowStock'] }, quantity: { min: 1, max: 5 } }} search="pen" categories={[]} onClear={clear} onClearSearch={search} />);
  expect(screen.getByRole('region', { name: 'Active filter criteria' })).toHaveTextContent('Stock: 1 to 5');
  await userEvent.click(screen.getByRole('button', { name: 'Clear Status filter' }));
  expect(clear).toHaveBeenCalledWith('status');
  await userEvent.click(screen.getByRole('button', { name: 'Clear global search' }));
  expect(search).toHaveBeenCalledOnce();
});
