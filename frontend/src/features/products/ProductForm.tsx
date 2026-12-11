import { useRef, useState, type FormEvent } from 'react';
import { createProduct, updateProduct, type ProductDetails } from './productApi';
import { validateProduct, type ProductDraft, type ProductErrors } from './productValidation';

interface Props { onCreated: () => void; onCancel: () => void; product?: ProductDetails }
const initial: ProductDraft = { name: '', sku: '', category: '', unitPrice: '', lowStockThreshold: '', description: '' };
// Empty values and a trailing decimal point are editable drafts, not valid submissions.
const priceDraftPattern = /^(?:[0-9]+(?:\.[0-9]{0,2})?)?$/;

export default function ProductForm({ onCreated, onCancel, product }: Props) {
  const [draft, setDraft] = useState<ProductDraft>(() => product ? {
    name: product.name, sku: product.sku, category: product.category,
    unitPrice: `${BigInt(product.unitPriceCents) / 100n}.${String(BigInt(product.unitPriceCents) % 100n).padStart(2, '0')}`,
    lowStockThreshold: String(product.lowStockThreshold), description: product.description ?? '',
  } : initial);
  const [errors, setErrors] = useState<ProductErrors>({});
  const [message, setMessage] = useState('');
  const [pending, setPending] = useState(false);
  const [uncertain, setUncertain] = useState(false);
  const submitting = useRef(false);
  const errorSummary = useRef<HTMLDivElement>(null);

  function showErrors(next: ProductErrors, text: string) {
    setErrors(next); setMessage(text);
    requestAnimationFrame(() => errorSummary.current?.focus());
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (submitting.current || uncertain) return;
    const invalid = validateProduct(draft);
    if (Object.keys(invalid).length > 0) { showErrors(invalid, 'Check the highlighted product details.'); return; }
    submitting.current = true; setPending(true); setErrors({}); setMessage('');
    const outcome = product ? await updateProduct(product.id, draft) : await createProduct(draft);
    submitting.current = false; setPending(false);
    if (outcome.kind === 'created') { onCreated(); return; }
    if (outcome.kind === 'uncertain') {
      setUncertain(true);
      showErrors({}, 'We could not confirm whether this product was saved. Close this form and reload inventory before trying again.');
      return;
    }
    const next: ProductErrors = {};
    for (const field of Object.keys(initial) as (keyof ProductDraft)[]) {
      const messages = outcome.problem.errors?.[field];
      if (messages?.length) next[field] = messages[0];
    }
    showErrors(next, outcome.problem.title ?? 'The product could not be saved. Check your details.');
  }

  return <section className="product-form-panel" aria-labelledby="add-title">
    <h2 id="add-title">{product ? 'Edit product' : 'Add product'}</h2><p>{product ? 'SKU and stock quantity are preserved. Edit product details below.' : 'New products start with zero stock.'}</p>
    <form onSubmit={submit} noValidate aria-busy={pending}>
      {message && <div className="form-error-summary" role="alert" tabIndex={-1} ref={errorSummary}>{message}</div>}
      <fieldset disabled={pending}>
        <legend className="sr-only">Product details</legend>
        <div className="form-grid">
          {(['name', 'sku', 'category', 'unitPrice', 'lowStockThreshold'] as const).map(field => {
            const labels = { name: 'Name', sku: 'SKU', category: 'Category', unitPrice: 'Unit price (USD)', lowStockThreshold: 'Low-stock threshold' };
            return <div className="form-field" key={field}>
              <label htmlFor={`product-${field}`}>{labels[field]} <span aria-hidden="true">*</span></label>
              <input id={`product-${field}`} name={field} required autoFocus={field === 'name'}
                readOnly={Boolean(product && field === 'sku')}
                inputMode={field === 'unitPrice' ? 'decimal' : field === 'lowStockThreshold' ? 'numeric' : 'text'}
                value={draft[field]} aria-invalid={Boolean(errors[field])} aria-describedby={errors[field] ? `${field}-error` : undefined}
                onChange={event => {
                  const value = event.target.value;
                  if (field !== 'unitPrice' || priceDraftPattern.test(value)) setDraft({ ...draft, [field]: value });
                }}
                onPaste={field === 'unitPrice' ? event => {
                  const input = event.currentTarget;
                  const start = input.selectionStart ?? input.value.length;
                  const end = input.selectionEnd ?? start;
                  const next = input.value.slice(0, start) + event.clipboardData.getData('text') + input.value.slice(end);
                  // Reject the whole invalid paste; never silently turn it into a different price.
                  if (!priceDraftPattern.test(next)) event.preventDefault();
                } : undefined} />
              {errors[field] && <p className="field-error" id={`${field}-error`}>{errors[field]}</p>}
            </div>;
          })}
          <div className="form-field full-width"><label htmlFor="product-description">Description (optional)</label>
            <textarea id="product-description" value={draft.description} onChange={event => setDraft({ ...draft, description: event.target.value })} /></div>
        </div>
        <div className="form-actions"><button type="submit" disabled={uncertain}>{pending ? 'Saving…' : 'Save product'}</button>
          <button type="button" className="secondary" onClick={onCancel}>{uncertain ? 'Close form' : 'Cancel'}</button></div>
      </fieldset>
    </form>
  </section>;
}
