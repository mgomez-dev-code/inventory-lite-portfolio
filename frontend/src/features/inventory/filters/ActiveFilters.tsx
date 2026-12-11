import { columnLabels, describeFilter, filterKeys, type FilterKey, type FilterOption, type InventoryFilters } from './filterModels';

interface Props { filters: InventoryFilters; search: string; categories: FilterOption[]; onClear: (key: FilterKey) => void; onClearSearch: () => void }
export default function ActiveFilters({ filters, search, categories, onClear, onClearSearch }: Props) {
  const keys = filterKeys.filter(key => filters[key]);
  if (!keys.length && !search.trim()) return <p className="filter-hint">No active filters.</p>;
  return <section aria-label="Active filter criteria" className="active-filters">
    {search.trim() && <div>Search: “{search}” <button className="secondary" onClick={onClearSearch} aria-label="Clear global search">Clear</button></div>}
    {keys.map(key => <div key={key}>{columnLabels[key]}: {describeFilter(key, filters, categories)}
      <button className="secondary" onClick={() => onClear(key)} aria-label={`Clear ${columnLabels[key]} filter`}>Clear</button></div>)}
  </section>;
}
