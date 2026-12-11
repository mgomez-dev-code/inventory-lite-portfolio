import { expect, test, type Page } from '@playwright/test';

async function open(page: Page, column: string) {
  await page.getByRole('button', { name: `Filter ${column}`, exact: true }).click();
}
async function close(page: Page) { await page.keyboard.press('Escape'); }
async function count(page: Page, expected: number) {
  await expect(page.getByRole('status').filter({ hasText: new RegExp(`^${expected} of \\d+ products$`) })).toBeVisible();
  await expect(page.locator('.ag-row')).toHaveCount(expected);
}
async function textFilter(page: Page, column: string, value: string) {
  await open(page, column);
  await page.getByRole('textbox', { name: 'Filter Value', exact: true }).fill(value);
  await close(page);
}
async function range(page: Page, column: string, minimum: string, maximum: string) {
  await open(page, column);
  await page.getByLabel(`${column} minimum`, { exact: true }).fill(minimum);
  await page.getByLabel(`${column} maximum`, { exact: true }).fill(maximum);
  await page.getByRole('button', { name: `Apply ${column} range`, exact: true }).click();
  await close(page);
}

test('F1–F10/F12–F14: real six-column filters, global search, boundaries, clearing, reset and keyboard', async ({ page, request }) => {
  test.setTimeout(60000);
  const token = `FILTER-${Date.now()}`;
  const definitions = [
    { name: 'Blue Pen', suffix: 'A', category: `Office-${token}`, price: '1.25', stock: 1, threshold: 5 },
    { name: 'Red Pen', suffix: 'B', category: `office-${token}`, price: '2.50', stock: 5, threshold: 5 },
    { name: 'Hammer', suffix: 'C', category: `Tools-${token}`, price: '10.00', stock: 6, threshold: 5 },
    { name: 'Empty', suffix: 'D', category: `Tools-${token}`, price: '0', stock: 0, threshold: 0 },
  ];
  const gridErrors: string[] = [];
  page.on('console', message => { if (message.type() === 'error' && message.text().includes('AG Grid')) gridErrors.push(message.text()); });
  for (const definition of definitions) {
    const response = await request.post('/api/products', { data: { name: `${token} ${definition.name}`, sku: `${token}-${definition.suffix}`, category: definition.category, unitPrice: definition.price, lowStockThreshold: definition.threshold } });
    expect(response.status()).toBe(201);
    const product = await response.json();
    if (definition.stock) expect((await request.post(`/api/products/${product.id}/movements`, { data: { type: 'StockIn', quantity: definition.stock } })).status()).toBe(201);
  }
  await page.goto('/');
  const search = page.getByLabel('Search by name or SKU');
  await search.fill(token); await count(page, 4);
  const summary = await page.getByRole('region', { name: 'Inventory summary' }).innerText();

  // Text columns are independent, case-insensitive substring filters.
  await textFilter(page, 'Product', 'pEn'); await count(page, 2);
  await textFilter(page, 'SKU', '-a'); await count(page, 1);
  await page.getByRole('button', { name: 'Clear Product filter', exact: true }).click(); await count(page, 1);
  await page.getByRole('button', { name: 'Clear SKU filter', exact: true }).click(); await count(page, 4);

  await open(page, 'Category');
  const categories = page.getByRole('group', { name: 'Category filter' });
  await expect(categories.getByRole('checkbox', { name: `Office-${token}`, exact: true })).toHaveCount(1);
  await expect(categories.getByRole('checkbox', { name: `office-${token}`, exact: true })).toHaveCount(0);
  await categories.getByRole('checkbox', { name: `Office-${token}`, exact: true }).check(); await count(page, 2);
  await categories.getByRole('checkbox', { name: `Tools-${token}`, exact: true }).check(); await count(page, 4);
  await close(page);
  await page.getByRole('button', { name: 'Clear Category filter', exact: true }).click();

  await open(page, 'Status');
  await page.getByRole('checkbox', { name: 'Low Stock', exact: true }).check();
  await page.getByRole('checkbox', { name: 'Out of Stock', exact: true }).check(); await count(page, 3);
  await close(page); await page.getByRole('button', { name: 'Clear Status filter', exact: true }).click();

  await range(page, 'Stock', '1', '5'); await count(page, 2);
  await range(page, 'Stock', '1', ''); await count(page, 3);
  await range(page, 'Stock', '', '5'); await count(page, 3);
  await range(page, 'Stock', '1', '5'); await count(page, 2);
  await open(page, 'Stock');
  await page.getByLabel('Stock minimum', { exact: true }).fill('6');
  await page.getByRole('button', { name: 'Apply Stock range' }).click();
  await expect(page.getByRole('alert')).toContainText('draft was not applied'); await count(page, 2);
  await page.getByLabel('Stock minimum', { exact: true }).fill('1.5');
  await page.getByRole('button', { name: 'Apply Stock range' }).click();
  await expect(page.getByRole('alert')).toContainText('whole numbers'); await count(page, 2);
  await close(page); await page.getByRole('button', { name: 'Clear Stock filter', exact: true }).click();
  await range(page, 'Price', '1.25', '2.50'); await count(page, 2);
  await range(page, 'Price', '', '1.25'); await count(page, 2);
  await range(page, 'Price', '2.50', ''); await count(page, 2);
  await open(page, 'Price');
  await page.getByLabel('Price minimum', { exact: true }).fill('1.001');
  await page.getByRole('button', { name: 'Apply Price range' }).click();
  await expect(page.getByRole('alert')).toContainText('two decimal places'); await count(page, 2);
  await close(page); await page.getByRole('button', { name: 'Clear Price filter', exact: true }).click();

  // All six column models plus global search, AND across columns and OR within selection.
  await textFilter(page, 'Product', 'pen'); await textFilter(page, 'SKU', '-a');
  await open(page, 'Category'); await page.getByRole('checkbox', { name: `Office-${token}`, exact: true }).check(); await close(page);
  await open(page, 'Status'); await page.getByRole('checkbox', { name: 'Low Stock', exact: true }).check(); await close(page);
  await range(page, 'Stock', '1', '5'); await range(page, 'Price', '1.25', '2.50'); await count(page, 1);
  await expect(page.getByRole('region', { name: 'Active filter criteria' })).toContainText('Stock: 1 to 5');
  await search.fill('not-a-match'); await count(page, 0);
  await expect(page.getByText('No products match these filters.', { exact: true })).toBeVisible();
  await search.fill(token); await count(page, 1);
  expect(await page.getByRole('region', { name: 'Inventory summary' }).innerText()).toBe(summary);
  await page.getByRole('button', { name: 'Reset All Filters', exact: true }).click();
  await expect(search).toHaveValue(''); await expect(page.getByText('No active filters.')).toBeVisible();
  for (const column of ['Product', 'SKU', 'Category', 'Status', 'Stock', 'Price'])
    await expect(page.getByRole('button', { name: `Filter ${column}`, exact: true })).toHaveAttribute('aria-pressed', 'false');

  // Reset also discards invalid unapplied drafts when their applied model is already null.
  await open(page, 'Stock'); await page.getByLabel('Stock minimum', { exact: true }).fill('-1');
  await page.getByRole('button', { name: 'Apply Stock range' }).click();
  await expect(page.getByRole('alert')).toBeVisible(); await close(page);
  await page.getByRole('button', { name: 'Reset All Filters', exact: true }).click();
  const stockButton = page.getByRole('button', { name: 'Filter Stock', exact: true });
  await stockButton.focus(); await page.keyboard.press('Enter');
  await expect(page.getByLabel('Stock minimum', { exact: true })).toHaveValue('');
  await expect(page.getByLabel('Stock minimum', { exact: true })).toBeFocused();
  await page.getByLabel('Stock minimum', { exact: true }).fill('0');
  await page.getByLabel('Stock maximum', { exact: true }).fill('5');
  await page.getByLabel('Stock maximum', { exact: true }).press('Enter'); await close(page);
  const clearStock = page.getByRole('button', { name: 'Clear Stock filter', exact: true });
  await clearStock.focus(); await page.keyboard.press('Enter');
  await expect(stockButton).toHaveAttribute('aria-pressed', 'false');
  expect(gridErrors).toEqual([]);
});

test('F11: preserve models through movements and edits, refresh categories and reevaluate membership', async ({ page, request }) => {
  const token = `MUTATE-${Date.now()}`;
  const product = await (await request.post('/api/products', { data: { name: `Mutable ${token}`, sku: token, category: `Original-${token}`, unitPrice: '1.25', lowStockThreshold: 5 } })).json();
  await request.post(`/api/products/${product.id}/movements`, { data: { type: 'StockIn', quantity: 3 } });
  await page.goto('/'); await page.getByLabel('Search by name or SKU').fill(token);
  await open(page, 'Status'); await page.getByRole('checkbox', { name: 'Low Stock', exact: true }).check(); await close(page);
  await range(page, 'Stock', '1', '5'); await count(page, 1);
  await page.getByRole('button', { name: `View Mutable ${token}`, exact: true }).click();
  const details = page.getByRole('region', { name: 'Product details' });
  await details.getByRole('button', { name: 'Stock In', exact: true }).click();
  await details.getByLabel('Quantity', { exact: true }).fill('3'); await details.getByRole('button', { name: 'Post Stock In' }).click();
  await expect(details.getByText('In Stock', { exact: true })).toBeVisible(); await count(page, 0);
  await expect(page.getByRole('region', { name: 'Active filter criteria' })).toContainText('Stock: 1 to 5');
  await page.getByRole('button', { name: 'Clear Stock filter', exact: true }).click(); await count(page, 0);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Low-stock threshold/).fill('10'); await details.getByRole('button', { name: 'Save product' }).click();
  await count(page, 1); await expect(page.getByRole('button', { name: 'Filter Status', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await open(page, 'Category'); await page.getByRole('checkbox', { name: `Original-${token}`, exact: true }).check(); await close(page);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Category/).fill(`New-${token}`); await details.getByRole('button', { name: 'Save product' }).click();
  await count(page, 0);
  await open(page, 'Category');
  await expect(page.getByRole('checkbox', { name: `New-${token}`, exact: true })).toBeVisible();
  await expect(page.getByRole('checkbox', { name: `${`Original-${token}`.toUpperCase()} (no products)`, exact: true })).toBeChecked();
  await close(page); await page.getByRole('button', { name: 'Clear Category filter', exact: true }).click(); await count(page, 1);
  await textFilter(page, 'Product', 'Mutable');
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Name/).fill(`Renamed ${token}`); await details.getByRole('button', { name: 'Save product' }).click(); await count(page, 0);
  await expect(page.getByLabel('Search by name or SKU')).toHaveValue(token);
  await expect(page.getByRole('region', { name: 'Active filter criteria' })).toContainText('Mutable');
});
