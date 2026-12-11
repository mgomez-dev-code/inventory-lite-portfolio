import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react';
import { getInventory, type InventorySnapshot } from './api/inventory';
import ProductForm from './features/products/ProductForm';
import ProductDetailsPanel from './features/products/ProductDetailsPanel';
import { categoryOptions, filterKeys, matchesInventoryFilters, sameFilters, type FilterKey, type FilterResets, type InventoryFilters } from './features/inventory/filters/filterModels';
import ActiveFilters from './features/inventory/filters/ActiveFilters';

type State = { kind: 'loading' } | { kind: 'error' } | { kind: 'ready'; data: InventorySnapshot; refreshError?: boolean };
const InventoryGrid = lazy(() => import('./features/inventory/InventoryGrid'));

export default function App() {
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [request, setRequest] = useState(0);
  const [showForm, setShowForm] = useState(false);
  const [search, setSearch] = useState('');
  const [announcement, setAnnouncement] = useState('');
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [detailRevision, setDetailRevision] = useState(0);
  const [detailEditing, setDetailEditing] = useState(false);
  const [filters, setFilters] = useState<InventoryFilters>({});
  const [filterResets, setFilterResets] = useState<FilterResets>({});
  const updateFilters = useCallback((next: InventoryFilters) => setFilters(current => sameFilters(current, next) ? current : next), []);
  const addButton = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const controller = new AbortController();
    getInventory(controller.signal).then(
      data => { if (!controller.signal.aborted) setState({ kind: 'ready', data }); },
      () => { if (!controller.signal.aborted) setState(current => current.kind === 'ready' ? { ...current, refreshError: true } : { kind: 'error' }); },
    );
    return () => controller.abort();
  }, [request]);

  function retry() {
    setState(current => current.kind === 'ready' ? { ...current, refreshError: false } : { kind: 'loading' });
    setRequest(value => value + 1);
  }
  function closeForm() { setShowForm(false); requestAnimationFrame(() => addButton.current?.focus()); }
  function productCreated() { closeForm(); setAnnouncement('Product saved.'); retry(); }
  function productEdited() { setAnnouncement('Product updated.'); retry(); }
  function stockSaved() { setAnnouncement('Stock movement saved.'); retry(); }
  function selectProduct(id: number) { setSelectedId(id); setShowForm(false); setAnnouncement(''); }
  function reloadInventory() { retry(); setDetailRevision(value => value + 1); }
  function clearFilter(key: FilterKey) {
    setFilters(current => { const next = { ...current }; delete next[key]; return next; });
    setFilterResets(current => ({ ...current, [key]: (current[key] ?? 0) + 1 }));
  }
  function resetAllFilters() {
    setFilters({}); setSearch('');
    setFilterResets(current => Object.fromEntries(filterKeys.map(key => [key, (current[key] ?? 0) + 1])));
  }
  const matches = state.kind === 'ready' ? state.data.products.filter(product => matchesInventoryFilters(product, filters, search)).length : 0;

  return (
    <div className="app-shell">
      <a className="skip-link" href="#main">Skip to inventory</a>
      <header className="topbar">
        <a className="brand" href="/" aria-label="Inventory Lite home"><span className="brand-mark" aria-hidden="true">IL</span>Inventory <strong>Lite</strong></a>
        <span className="workspace-label">Your shop, at a glance</span>
      </header>
      <main id="main">
        <div className="page-heading"><p className="eyebrow">WORKSPACE / INVENTORY</p><h1>Inventory overview</h1><p>A clear view of your products and stock.</p></div>
        {state.kind === 'loading' && <div className="notice" role="status">Loading inventory…</div>}
        {state.kind === 'error' && <section className="notice error" role="alert"><h2>Inventory is unavailable</h2><p>We couldn’t load your inventory. Please try again.</p><button onClick={retry}>Try again</button></section>}
        {state.kind === 'ready' && <>
          {announcement && <p className="success-notice" role="status">{announcement}</p>}
          {state.refreshError && <div className="notice error" role="alert"><p>Inventory could not be refreshed. Displayed totals may be out of date. A saved product does not need to be submitted again.</p><button disabled={detailEditing} onClick={reloadInventory}>Reload inventory</button></div>}
          <section className="summary-grid" aria-label="Inventory summary">
            {([
              ['Total products', state.data.summary.totalProducts, 'All catalog items', 'neutral'],
              ['Low stock', state.data.summary.lowStockProducts, 'At or below threshold', 'amber'],
              ['Out of stock', state.data.summary.outOfStockProducts, 'No units available', 'red'],
              ['Categories', state.data.summary.distinctCategories, 'Across your catalog', 'teal'],
            ] as const).map(([label, value, hint, tone]) => <article className={`summary-card ${tone}`} key={label}><h2>{label}</h2><p className="metric">{value}</p><p className="hint">{hint}</p></article>)}
          </section>
          {showForm && <ProductForm onCreated={productCreated} onCancel={closeForm} />}
          {selectedId !== null && <ProductDetailsPanel key={selectedId} id={selectedId} revision={detailRevision} onSaved={productEdited} onStockSaved={stockSaved} onEditingChange={setDetailEditing} onClose={() => { setSelectedId(null); requestAnimationFrame(() => addButton.current?.focus()); }} />}
          <section className="inventory-panel" aria-labelledby="products-title">
            <div className="panel-heading"><h2 id="products-title">Products</h2><button ref={addButton} onClick={() => { setSelectedId(null); setShowForm(true); setAnnouncement(''); }} disabled={showForm || detailEditing}>Add Product</button></div>
            <div className="inventory-toolbar"><label htmlFor="product-search">Search by name or SKU</label>
              <div className="search-controls"><input id="product-search" type="search" value={search} onChange={event => setSearch(event.target.value)} />
                {search && <button className="secondary" onClick={() => setSearch('')}>Clear search</button>}
                <button className="secondary" disabled={detailEditing} onClick={reloadInventory}>Reload inventory</button>
                <button className="secondary" onClick={resetAllFilters}>Reset All Filters</button></div>
              <p role="status">{matches} of {state.data.products.length} products</p>
              <ActiveFilters filters={filters} search={search} categories={categoryOptions(state.data.products)} onClear={clearFilter} onClearSearch={() => setSearch('')} /></div>
            {state.data.products.length === 0 ? <div className="empty-state"><span className="empty-symbol" aria-hidden="true">▧</span><h3>Your inventory starts here</h3><p>No products yet. Products will appear here once added to your catalog.</p></div>
              : <><Suspense fallback={<p role="status">Loading product table…</p>}><InventoryGrid products={state.data.products} search={search} onSelect={selectProduct} selectionDisabled={showForm || detailEditing} filters={filters} resets={filterResets} onFiltersChange={updateFilters} /></Suspense>
                {matches === 0 && <div className="search-empty" role="status"><p>{Object.keys(filters).length ? 'No products match these filters.' : 'No products match your search.'}</p>
                  {Object.keys(filters).length ? <button className="secondary" onClick={resetAllFilters}>Reset filters and search</button> : <button className="secondary" onClick={() => setSearch('')}>Reset search</button>}</div>}</>}
          </section>
          <p className="source-note">Summary totals reflect your complete saved inventory.</p>
        </>}
      </main>
      <footer>Inventory Lite <span>Local workspace</span></footer>
    </div>
  );
}
