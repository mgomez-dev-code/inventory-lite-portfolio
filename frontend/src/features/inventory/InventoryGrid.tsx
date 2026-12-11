import { useCallback, useEffect, useMemo, useState } from 'react';
import { AgGridReact } from 'ag-grid-react';
import { CellStyleModule, ClientSideRowModelModule, CustomFilterModule, ExternalFilterModule, TextFilterModule, themeQuartz,
  type ColDef, type DoesFilterPassParams, type GridApi, type IRowNode, type ITextFilterParams } from 'ag-grid-community';
import type { InventoryProduct } from '../../api/inventory';
import { formatUsdCents } from '../../formatting/usd';
import { matchesProductSearch } from './search';
import MultiSelectFilter from './filters/MultiSelectFilter';
import RangeFilter from './filters/RangeFilter';
import { numberComparator, statusComparator, textComparator } from './sorting/comparators';
import { categoryOptions, columnLabels, filterKeys, rangeMatches, sameFilters, selectionMatches, statusOptions, textMatches,
  type FilterResets, type InventoryFilters, type RangeModel, type SelectionModel } from './filters/filterModels';

const modules = [ClientSideRowModelModule, ExternalFilterModule, CellStyleModule, TextFilterModule, CustomFilterModule];
const theme = themeQuartz.withParams({ accentColor: '#17685d', fontFamily: 'inherit', headerBackgroundColor: '#f5f8f7', borderColor: '#dfe7e6' });
const statusLabels = { OutOfStock: 'Out of Stock', LowStock: 'Low Stock', InStock: 'In Stock' };
const categoryFilter = { component: MultiSelectFilter, doesFilterPass: (params: DoesFilterPassParams<InventoryProduct, unknown, SelectionModel>) => Boolean(params.data && selectionMatches(params.data.categoryKey, params.model)) };
const statusFilter = { component: MultiSelectFilter, doesFilterPass: (params: DoesFilterPassParams<InventoryProduct, unknown, SelectionModel>) => Boolean(params.data && selectionMatches(params.data.status, params.model)) };
const stockFilter = { component: RangeFilter, doesFilterPass: (params: DoesFilterPassParams<InventoryProduct, unknown, RangeModel>) => Boolean(params.data && rangeMatches(params.data.quantity, params.model)) };
const priceFilter = { component: RangeFilter, doesFilterPass: (params: DoesFilterPassParams<InventoryProduct, unknown, RangeModel>) => Boolean(params.data && rangeMatches(params.data.unitPriceCents, params.model)) };
const textParams: ITextFilterParams = { filterOptions: ['contains'], maxNumConditions: 1, defaultOption: 'contains', debounceMs: 0, trimInput: true, caseSensitive: false,
  buttons: ['reset'], textFormatter: value => value == null ? null : String(value).toUpperCase(),
  textMatcher: params => textMatches(String(params.value ?? ''), params.filterText ?? '') };

interface Props { products: InventoryProduct[]; search: string; onSelect: (id: number) => void; selectionDisabled: boolean;
  filters: InventoryFilters; resets: FilterResets; onFiltersChange: (filters: InventoryFilters) => void }
export default function InventoryGrid({ products, search, onSelect, selectionDisabled, filters, resets, onFiltersChange }: Props) {
  const [api, setApi] = useState<GridApi<InventoryProduct> | null>(null);
  const categories = useMemo(() => categoryOptions(products), [products]);
  useEffect(() => {
    if (api && !api.isDestroyed() && !sameFilters(api.getFilterModel() as InventoryFilters, filters)) api.setFilterModel(filters);
  }, [api, filters]);
  const columns = useMemo<ColDef<InventoryProduct>[]>(() => [
    { field: 'name', headerName: 'Product', minWidth: 170, flex: 2, comparator: textComparator, filter: 'agTextColumnFilter', filterParams: { ...textParams, filterPlaceholder: 'Product contains…' },
      cellRenderer: (params: { data?: InventoryProduct }) => params.data ? <button className="product-link" disabled={selectionDisabled} onClick={() => onSelect(params.data!.id)} aria-label={`View ${params.data.name}`}>{params.data.name}</button> : null },
    { field: 'sku', headerName: 'SKU', minWidth: 120, comparator: textComparator, filter: 'agTextColumnFilter', filterParams: { ...textParams, filterPlaceholder: 'SKU contains…' } },
    { field: 'category', headerName: 'Category', minWidth: 130, comparator: textComparator, filter: categoryFilter, filterParams: { label: 'Category', options: categories } },
    { field: 'quantity', headerName: 'Stock', minWidth: 95, comparator: numberComparator, cellDataType: 'number', filter: stockFilter, filterParams: { label: 'Stock', resetVersion: resets.quantity ?? 0 } },
    { field: 'unitPriceCents', headerName: 'Price', minWidth: 125, comparator: numberComparator, cellDataType: 'number', filter: priceFilter, filterParams: { label: 'Price', price: true, resetVersion: resets.unitPriceCents ?? 0 }, valueFormatter: params => formatUsdCents(params.value ?? 0) },
    { field: 'status', headerName: 'Status', minWidth: 145, comparator: statusComparator, filter: statusFilter, filterParams: { label: 'Status', options: statusOptions }, valueFormatter: params => params.value ? statusLabels[params.value as InventoryProduct['status']] : '',
      cellClass: params => `stock-status status-${params.value}` },
  ], [onSelect, selectionDisabled, categories, resets.quantity, resets.unitPriceCents]);
  const present = useCallback(() => search.trim().length > 0, [search]);
  const passes = useCallback((node: IRowNode<InventoryProduct>) => Boolean(node.data && matchesProductSearch(node.data, search)), [search]);

  return <><div className="filter-launchers" role="group" aria-label="Column filters">
    {filterKeys.map(key => <button key={key} className="secondary" disabled={!api} aria-pressed={Boolean(filters[key])} onClick={() => { void api?.showColumnFilter(key); }}>Filter {columnLabels[key]}</button>)}
  </div><div className="inventory-grid" aria-label="Inventory products">
    <AgGridReact<InventoryProduct> modules={modules} theme={theme} rowData={products} columnDefs={columns}
      defaultColDef={{ flex: 1, sortable: true, sortingOrder: ['asc', 'desc', null], unSortIcon: true, filter: false, resizable: true, cellDataType: false, suppressHeaderFilterButton: true }}
      suppressMultiSort suppressMaintainUnsortedOrder={false} ensureDomOrder animateRows={false}
      enableFilterHandlers onGridReady={event => setApi(event.api)} popupParent={document.body}
      onFilterChanged={event => onFiltersChange(event.api.getFilterModel() as InventoryFilters)}
      getRowId={params => String(params.data.id)} isExternalFilterPresent={present} doesExternalFilterPass={passes}
      overlayNoRowsTemplate="<span>No products match the active criteria.</span>" />
  </div></>;
}
