import { useEffect, useRef, useState } from 'react';
import { getProduct, ProductReadError, type ProductDetails } from './productApi';
import ProductForm from './ProductForm';
import StockMovementForm from '../stock/StockMovementForm';
import MovementHistory from '../stock/MovementHistory';
import type { MovementType } from '../stock/stockApi';
import { formatUsdCents } from '../../formatting/usd';

type State = { kind: 'loading' } | { kind: 'error'; missing: boolean } | { kind: 'ready'; product: ProductDetails };
interface Props { id: number; revision: number; onClose: () => void; onSaved: () => void; onStockSaved?: () => void; onEditingChange: (editing: boolean) => void }
const statuses = { OutOfStock: 'Out of Stock', LowStock: 'Low Stock', InStock: 'In Stock' };

export default function ProductDetailsPanel({ id, revision, onClose, onSaved, onStockSaved, onEditingChange }: Props) {
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [editing, setEditing] = useState(false);
  const [reload, setReload] = useState(0);
  const heading = useRef<HTMLHeadingElement>(null);
  const [movementType, setMovementType] = useState<MovementType | null>(null);
  const [showHistory, setShowHistory] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    setState({ kind: 'loading' });
    getProduct(id, controller.signal).then(
      product => { if (!controller.signal.aborted) setState({ kind: 'ready', product }); },
      error => { if (!controller.signal.aborted) setState({ kind: 'error', missing: error instanceof ProductReadError && error.missing }); },
    );
    return () => controller.abort();
  }, [id, revision, reload]);

  useEffect(() => { heading.current?.focus(); }, []);

  function refresh() { setState({ kind: 'loading' }); setReload(value => value + 1); }
  function edited() { setEditing(false); onEditingChange(false); refresh(); onSaved(); requestAnimationFrame(() => heading.current?.focus()); }
  function closeMovement() { setMovementType(null); onEditingChange(false); requestAnimationFrame(() => heading.current?.focus()); }
  function movementSaved() { closeMovement(); setShowHistory(true); refresh(); (onStockSaved ?? onSaved)(); }
  function openMovement(type: MovementType) { setMovementType(type); onEditingChange(true); }

  return <section className="product-details-panel" aria-labelledby="details-title">
    <div className="details-heading"><h2 id="details-title" tabIndex={-1} ref={heading}>Product details</h2><button className="secondary" onClick={onClose} disabled={editing || movementType !== null}>Close details</button></div>
    {state.kind === 'loading' && <p role="status">Loading product details…</p>}
    {state.kind === 'error' && <div role="alert"><p>{state.missing ? 'Product was not found.' : 'Product details could not be loaded. If you saved changes, do not submit them again.'}</p>
      <button className="secondary" onClick={refresh}>Reload details</button></div>}
    {state.kind === 'ready' && (editing ? <ProductForm key={state.product.id} product={state.product} onCreated={edited} onCancel={() => { setEditing(false); onEditingChange(false); requestAnimationFrame(() => heading.current?.focus()); }} /> : <>
      <h3>{state.product.name}</h3>
      <dl className="product-details-list">
        <div><dt>SKU</dt><dd>{state.product.sku}</dd></div>
        <div><dt>Category</dt><dd>{state.product.category}</dd></div>
        <div><dt>Unit price</dt><dd>{formatUsdCents(state.product.unitPriceCents)}</dd></div>
        <div><dt>Stock quantity</dt><dd>{state.product.quantity}</dd></div>
        <div><dt>Stock status</dt><dd>{statuses[state.product.status]}</dd></div>
        <div><dt>Low-stock threshold</dt><dd>{state.product.lowStockThreshold}</dd></div>
        <div><dt>Description</dt><dd className="product-description">{state.product.description || 'No description.'}</dd></div>
      </dl>
      {movementType ? <StockMovementForm productId={id} type={movementType} available={state.product.quantity} onSaved={movementSaved} onCancel={closeMovement} />
        : <div className="form-actions"><button onClick={() => { setEditing(true); onEditingChange(true); }}>Edit product</button>
          <button onClick={() => openMovement('StockIn')}>Stock In</button><button onClick={() => openMovement('StockOut')}>Stock Out</button></div>}
      <button className="secondary history-toggle" disabled={movementType !== null} onClick={() => setShowHistory(value => !value)}>{showHistory ? 'Hide movement history' : 'Show movement history'}</button>
      {showHistory && <MovementHistory productId={id} />}
    </>)}
  </section>;
}
