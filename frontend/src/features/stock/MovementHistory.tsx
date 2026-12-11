import { useEffect, useState } from 'react';
import { getHistory, type Movement } from './stockApi';

type State = { kind: 'loading' } | { kind: 'error' } | { kind: 'ready'; movements: Movement[] };
const formatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'long' });
export default function MovementHistory({ productId }: { productId: number }) {
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [reload, setReload] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    getHistory(productId, controller.signal).then(
      movements => { if (!controller.signal.aborted) setState({ kind: 'ready', movements }); },
      () => { if (!controller.signal.aborted) setState({ kind: 'error' }); },
    );
    return () => controller.abort();
  }, [productId, reload]);
  function refresh() { setState({ kind: 'loading' }); setReload(value => value + 1); }
  return <section className="movement-history" aria-labelledby="movement-history-title">
    <h3 id="movement-history-title">Movement history</h3>
    <p>Newest first. Dates shown in your local time ({Intl.DateTimeFormat().resolvedOptions().timeZone}).</p>
    {state.kind === 'loading' && <p role="status">Loading movement history…</p>}
    {state.kind === 'error' && <div role="alert"><p>Movement history could not be loaded. If a movement was saved, do not submit it again.</p><button className="secondary" onClick={refresh}>Reload history</button></div>}
    {state.kind === 'ready' && (state.movements.length === 0 ? <p>No movements recorded for this product.</p> : <div className="history-scroll"><table>
      <caption className="sr-only">Posted stock movements</caption>
      <thead><tr><th>Type</th><th>Quantity</th><th>Date/time</th><th>Note</th></tr></thead>
      <tbody>{state.movements.map(movement => <tr key={movement.id}><td>{movement.type === 'StockIn' ? 'Stock In' : 'Stock Out'}</td><td>{movement.quantity}</td>
        <td><time dateTime={movement.postedAtUtc}>{formatter.format(new Date(movement.postedAtUtc))}</time></td><td>{movement.note || '—'}</td></tr>)}</tbody>
    </table></div>)}
  </section>;
}
