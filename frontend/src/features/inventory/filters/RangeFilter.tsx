import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { useGridFilterDisplay } from 'ag-grid-react';
import { centsText, parseRange, type RangeModel } from './filterModels';

export interface RangeProps {
  model: RangeModel | null;
  onModelChange: (model: RangeModel | null) => void;
  label: string;
  price?: boolean;
  resetVersion?: number;
}

export function RangeEditor({ model, onModelChange, label, price = false, resetVersion = 0, focusRef }: RangeProps & { focusRef?: React.RefObject<HTMLInputElement | null> }) {
  const format = (value?: number) => value === undefined ? '' : price ? centsText(value) : String(value);
  const [minimum, setMinimum] = useState(() => format(model?.min));
  const [maximum, setMaximum] = useState(() => format(model?.max));
  const [error, setError] = useState('');
  const id = useId();
  const min = model?.min, max = model?.max;
  useEffect(() => {
    setMinimum(min === undefined ? '' : price ? centsText(min) : String(min));
    setMaximum(max === undefined ? '' : price ? centsText(max) : String(max)); setError('');
  }, [min, max, price, resetVersion]);

  function apply(event: FormEvent) {
    event.preventDefault();
    const result = parseRange(minimum, maximum, price);
    if (result.error) { setError(result.error); return; }
    setError(''); onModelChange(result.model);
  }
  function clear() { setMinimum(''); setMaximum(''); setError(''); onModelChange(null); }
  return <form className="column-filter-editor" onSubmit={apply} noValidate aria-label={`${label} range filter`}>
    <fieldset><legend>{label} range{price ? ' (USD)' : ''}</legend>
      <p id={`${id}-hint`}>Optional inclusive bounds. Drafts apply only after validation.</p>
      <label htmlFor={`${id}-min`}>{label} minimum</label>
      <input id={`${id}-min`} ref={focusRef} inputMode={price ? 'decimal' : 'numeric'} value={minimum} onChange={event => setMinimum(event.target.value)}
        aria-invalid={Boolean(error)} aria-describedby={error ? `${id}-error` : `${id}-hint`} />
      <label htmlFor={`${id}-max`}>{label} maximum</label>
      <input id={`${id}-max`} inputMode={price ? 'decimal' : 'numeric'} value={maximum} onChange={event => setMaximum(event.target.value)}
        aria-invalid={Boolean(error)} aria-describedby={error ? `${id}-error` : `${id}-hint`} />
      {error && <p id={`${id}-error`} className="field-error" role="alert">{error}</p>}
      <div className="form-actions"><button type="submit">Apply {label} range</button><button type="button" className="secondary" onClick={clear}>Clear {label} filter</button></div>
    </fieldset>
  </form>;
}

export default function RangeFilter(props: RangeProps) {
  const focus = useRef<HTMLInputElement>(null);
  useGridFilterDisplay({ afterGuiAttached: () => focus.current?.focus() });
  return <RangeEditor {...props} focusRef={focus} />;
}
