import { useRef, useState, type FormEvent } from 'react';
import { postMovement, validateMovementQuantity, type MovementType } from './stockApi';

interface Props { productId: number; type: MovementType; available: number; onSaved: () => void; onCancel: () => void }
export default function StockMovementForm({ productId, type, available, onSaved, onCancel }: Props) {
  const [quantity, setQuantity] = useState('');
  const [note, setNote] = useState('');
  const [error, setError] = useState('');
  const [quantityError, setQuantityError] = useState<string>();
  const [pending, setPending] = useState(false);
  const [uncertain, setUncertain] = useState(false);
  const submitting = useRef(false);
  const summary = useRef<HTMLDivElement>(null);
  const title = type === 'StockIn' ? 'Stock In' : 'Stock Out';

  function fail(message: string, fieldError?: string) {
    setError(message); setQuantityError(fieldError);
    requestAnimationFrame(() => summary.current?.focus());
  }
  async function submit(event: FormEvent) {
    event.preventDefault();
    if (submitting.current || uncertain) return;
    const invalid = validateMovementQuantity(quantity, type, available);
    if (invalid) { fail('Check the movement quantity.', invalid); return; }
    submitting.current = true; setPending(true); setError(''); setQuantityError(undefined);
    const result = await postMovement(productId, type, Number(quantity), note);
    submitting.current = false; setPending(false);
    if (result.kind === 'saved') { onSaved(); return; }
    if (result.kind === 'uncertain') {
      setUncertain(true);
      fail('We could not confirm whether this movement was saved. Close the form and reload inventory and history before trying again.');
    } else fail(result.message, result.quantityError);
  }

  return <section className="stock-form" aria-labelledby="movement-form-title">
    <h3 id="movement-form-title">Record {title}</h3><p>Available stock: {available}</p>
    <form onSubmit={submit} noValidate aria-busy={pending}>
      {error && <div className="form-error-summary" role="alert" tabIndex={-1} ref={summary}>{error}</div>}
      <fieldset disabled={pending}>
        <legend className="sr-only">{title} details</legend>
        <div className="form-field"><label htmlFor="movement-quantity">Quantity</label>
          <input id="movement-quantity" autoFocus required inputMode="numeric" value={quantity}
            aria-invalid={Boolean(quantityError)} aria-describedby={quantityError ? 'movement-quantity-error' : undefined}
            onChange={event => setQuantity(event.target.value)} />
          {quantityError && <p className="field-error" id="movement-quantity-error">{quantityError}</p>}</div>
        <div className="form-field"><label htmlFor="movement-note">Note (optional)</label>
          <textarea id="movement-note" value={note} onChange={event => setNote(event.target.value)} /></div>
        <p>Posted movements cannot be edited or deleted.</p>
        <div className="form-actions"><button disabled={uncertain} type="submit">{pending ? 'Posting…' : `Post ${title}`}</button>
          <button type="button" className="secondary" onClick={onCancel}>{uncertain ? 'Close movement form' : 'Cancel movement'}</button></div>
      </fieldset>
    </form>
  </section>;
}
