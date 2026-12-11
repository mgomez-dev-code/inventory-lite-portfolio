import { useRef } from 'react';
import { useGridFilterDisplay } from 'ag-grid-react';
import type { FilterOption, SelectionModel } from './filterModels';

export interface MultiSelectProps {
  model: SelectionModel | null;
  onModelChange: (model: SelectionModel | null) => void;
  label: string;
  options: FilterOption[];
}

// The editor is also independently testable; the adapter supplies AG Grid popup lifecycle hooks.
export function MultiSelectEditor({ model, onModelChange, label, options, focusRef }: MultiSelectProps & { focusRef?: React.RefObject<HTMLFieldSetElement | null> }) {
  const values = model?.values ?? [];
  const choices = [...options, ...values.filter(value => !options.some(option => option.value === value)).map(value => ({ value, label: `${value} (no products)` }))];
  function toggle(value: string) {
    const next = values.includes(value) ? values.filter(selected => selected !== value) : [...values, value];
    onModelChange(next.length ? { values: next } : null);
  }
  return <fieldset className="column-filter-editor" aria-label={`${label} filter`} ref={focusRef} tabIndex={-1}>
    <legend>{label} filter</legend>
    <p>Match any selected value. No selection includes all.</p>
    {choices.length === 0 && <p>No categories available.</p>}
    {choices.map(option => <label className="filter-choice" key={option.value}><input type="checkbox" checked={values.includes(option.value)} onChange={() => toggle(option.value)} />{option.label}</label>)}
    <button type="button" className="secondary" onClick={() => onModelChange(null)}>Clear {label} filter</button>
  </fieldset>;
}

export default function MultiSelectFilter(props: MultiSelectProps) {
  const focus = useRef<HTMLFieldSetElement>(null);
  useGridFilterDisplay({ afterGuiAttached: () => focus.current?.focus() });
  return <MultiSelectEditor {...props} focusRef={focus} />;
}
