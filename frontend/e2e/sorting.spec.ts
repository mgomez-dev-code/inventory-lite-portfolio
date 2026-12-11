import { expect, test, type Page } from '@playwright/test';

test('exact USD display preserves cents at the accepted maximum through filtering, sorting and reload', async ({ page, request }) => {
  const token = `PRICE-EXACT-${Date.now()}`;
  const fixtures = [
    { price: '90071992547409.91', cents: 9007199254740991, display: '$90,071,992,547,409.91' },
    { price: '1.25', cents: 125, display: '$1.25' },
    { price: '90071992547409.90', cents: 9007199254740990, display: '$90,071,992,547,409.90' },
    { price: '0', cents: 0, display: '$0.00' },
  ];
  const ids: number[] = [];
  for (const [index, fixture] of fixtures.entries()) {
    const created = await request.post('/api/products', { data: { name: `${token} ${index}`, sku: `${token}-${index}`, category: 'Price regression', unitPrice: fixture.price, lowStockThreshold: 0 } });
    expect(created.status()).toBe(201);
    const product = await created.json(); ids.push(product.id);
    expect(product.unitPriceCents).toBe(fixture.cents);
  }
  await page.goto('/'); await page.getByLabel('Search by name or SKU').fill(token);
  await expectRows(page, ids);
  for (const [index, fixture] of fixtures.entries())
    await expect(page.locator(`.ag-row[row-id="${ids[index]}"] [col-id="unitPriceCents"]`)).toHaveText(fixture.display);
  await header(page, 'Price').click(); await expectRows(page, [ids[3], ids[1], ids[2], ids[0]]);
  await range(page, 'Price', '90071992547409.90', '90071992547409.91');
  await expectRows(page, [ids[2], ids[0]]);
  await page.getByRole('button', { name: `View ${token} 0`, exact: true }).click();
  const details = page.getByRole('region', { name: 'Product details' });
  await expect(details.getByText(fixtures[0].display, { exact: true })).toBeVisible();
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await expect(details.getByLabel(/^Unit price/)).toHaveValue(fixtures[0].price);
  await details.getByRole('button', { name: 'Cancel', exact: true }).click();
  await page.reload(); await page.getByLabel('Search by name or SKU').fill(token);
  await expectRows(page, ids);
  await expect(page.locator(`.ag-row[row-id="${ids[0]}"] [col-id="unitPriceCents"]`)).toHaveText(fixtures[0].display);
  expect((await (await request.get(`/api/products/${ids[0]}`)).json()).unitPriceCents).toBe(fixtures[0].cents);
});

async function expectRows(page: Page, ids: number[]) {
  await expect.poll(async () => page.locator('.ag-row').evaluateAll(rows => rows.map(row => Number(row.getAttribute('row-id'))))).toEqual(ids);
}
function header(page: Page, column: string) { return page.getByRole('columnheader', { name: column, exact: true }); }
async function filterText(page: Page, column: string, text: string) {
  await page.getByRole('button', { name: `Filter ${column}`, exact: true }).click();
  await page.getByRole('textbox', { name: 'Filter Value', exact: true }).fill(text); await page.keyboard.press('Escape');
}
async function range(page: Page, column: string, min: string, max: string) {
  await page.getByRole('button', { name: `Filter ${column}`, exact: true }).click();
  await page.getByLabel(`${column} minimum`, { exact: true }).fill(min);
  await page.getByLabel(`${column} maximum`, { exact: true }).fill(max);
  await page.getByRole('button', { name: `Apply ${column} range`, exact: true }).click(); await page.keyboard.press('Escape');
}

test('S1–S8/S10/S11: six cycles, stable ties, modifiers, keyboard, all filters/search and reset', async ({ page, request }) => {
  test.setTimeout(60000);
  const token = `SORT-${Date.now()}`;
  const definitions = [
    { name: 'bravo', sku: 'b2', category: 'zeta', stock: 10, price: '10.00', threshold: 5 },
    { name: 'Alpha', sku: 'A10', category: 'alpha', stock: 2, price: '2.00', threshold: 5 },
    { name: 'alpha', sku: 'a2', category: 'ALPHA', stock: 100, price: '100.00', threshold: 5 },
    { name: 'charlie', sku: 'C', category: 'Beta', stock: 0, price: '0', threshold: 5 },
    { name: 'Delta', sku: 'd', category: 'gamma', stock: 10, price: '10.00', threshold: 20 },
  ];
  const ids: number[] = [];
  for (const definition of definitions) {
    const created = await request.post('/api/products', { data: { name: `${token} ${definition.name}`, sku: `${token}-${definition.sku}`, category: `${definition.category}-${token}`, unitPrice: definition.price, lowStockThreshold: definition.threshold } });
    expect(created.status()).toBe(201); const product = await created.json(); ids.push(product.id);
    if (definition.stock) expect((await request.post(`/api/products/${product.id}/movements`, { data: { type: 'StockIn', quantity: definition.stock } })).status()).toBe(201);
  }
  await page.goto('/'); const search = page.getByLabel('Search by name or SKU'); await search.fill(token);
  await expectRows(page, ids);
  const cards = await page.getByRole('region', { name: 'Inventory summary' }).innerText();
  const orders = [
    ['Product', [1, 2, 0, 3, 4], [4, 3, 0, 1, 2]], ['SKU', [1, 2, 0, 3, 4], [4, 3, 0, 2, 1]],
    ['Category', [1, 2, 3, 4, 0], [0, 4, 3, 1, 2]], ['Stock', [3, 1, 0, 4, 2], [2, 0, 4, 1, 3]],
    ['Price', [3, 1, 0, 4, 2], [2, 0, 4, 1, 3]], ['Status', [3, 1, 4, 0, 2], [0, 2, 1, 4, 3]],
  ] as const;
  for (const [column, ascending, descending] of orders) {
    await header(page, column).click(); await expect(header(page, column)).toHaveAttribute('aria-sort', 'ascending');
    await expectRows(page, ascending.map(index => ids[index]));
    await header(page, column).click(); await expect(header(page, column)).toHaveAttribute('aria-sort', 'descending');
    await expectRows(page, descending.map(index => ids[index]));
    await header(page, column).click(); await expect(header(page, column)).toHaveAttribute('aria-sort', 'none');
    await expectRows(page, ids);
  }
  await header(page, 'Product').click();
  for (const [column, modifier] of [['Stock', 'Shift'], ['Price', 'Control'], ['Category', 'Meta']] as const) {
    await header(page, column).click({ modifiers: [modifier] });
    await expect(header(page, column)).toHaveAttribute('aria-sort', 'ascending');
    await expect(page.locator('.ag-header-cell[aria-sort="ascending"], .ag-header-cell[aria-sort="descending"]')).toHaveCount(1);
  }
  await header(page, 'Product').focus(); await page.keyboard.press('Enter');
  await expectRows(page, [ids[1], ids[2], ids[0], ids[3], ids[4]]);
  await page.keyboard.press('Enter'); await expect(header(page, 'Product')).toHaveAttribute('aria-sort', 'descending');
  await page.keyboard.press('Enter'); await expectRows(page, ids);
  await header(page, 'Stock').focus(); await page.keyboard.press('Shift+Enter');
  await expect(header(page, 'Stock')).toHaveAttribute('aria-sort', 'ascending');

  // All six column filters plus global search remain active as sort columns change.
  await filterText(page, 'Product', 'alpha'); await filterText(page, 'SKU', `${token}-a`);
  await page.getByRole('button', { name: 'Filter Category', exact: true }).click();
  await page.getByRole('checkbox', { name: `ALPHA-${token}`, exact: true }).check(); await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Filter Status', exact: true }).click();
  await page.getByRole('checkbox', { name: 'Low Stock', exact: true }).check();
  await page.getByRole('checkbox', { name: 'In Stock', exact: true }).check(); await page.keyboard.press('Escape');
  await range(page, 'Stock', '2', '100'); await range(page, 'Price', '2.00', '100.00');
  await expect(header(page, 'Stock')).toHaveAttribute('aria-sort', 'ascending');
  await expectRows(page, [ids[1], ids[2]]);
  for (const column of ['Product', 'SKU', 'Category', 'Status', 'Stock', 'Price'])
    await expect(page.getByRole('button', { name: `Filter ${column}`, exact: true })).toHaveAttribute('aria-pressed', 'true');
  await header(page, 'Price').click(); await header(page, 'Price').click(); await expectRows(page, [ids[2], ids[1]]);
  await search.fill(`${token}-A10`); await expectRows(page, [ids[1]]);
  await search.fill('no-matching-product'); await expectRows(page, []);
  await expect(header(page, 'Price')).toHaveAttribute('aria-sort', 'descending');
  await search.fill(token); await expectRows(page, [ids[2], ids[1]]);
  await header(page, 'Stock').click(); await expectRows(page, [ids[1], ids[2]]);
  await page.getByRole('button', { name: 'Clear Product filter', exact: true }).click();
  await expect(header(page, 'Stock')).toHaveAttribute('aria-sort', 'ascending');
  await expectRows(page, [ids[1], ids[2]]);
  expect(await page.getByRole('region', { name: 'Inventory summary' }).innerText()).toBe(cards);
  await page.getByRole('button', { name: 'Reset All Filters', exact: true }).click();
  await expect(header(page, 'Stock')).toHaveAttribute('aria-sort', 'ascending');
  await expect(search).toHaveValue('');
  await search.fill(token); await expectRows(page, [ids[3], ids[1], ids[0], ids[4], ids[2]]);
  await header(page, 'Stock').click(); await expectRows(page, [ids[2], ids[0], ids[4], ids[1], ids[3]]);
  await header(page, 'Stock').click(); await expectRows(page, ids);
  expect(await page.getByRole('region', { name: 'Inventory summary' }).innerText()).toBe(cards);
});

test('S9: preserve sorting/filtering and reposition edited products and stock in both directions', async ({ page, request }) => {
  test.setTimeout(60000);
  const token = `SORT-MUTATE-${Date.now()}`;
  const ids: number[] = [];
  for (const [index, quantity] of [2, 10, 100].entries()) {
    const product = await (await request.post('/api/products', { data: { name: `${token} ${String.fromCharCode(65 + index)}`, sku: `${token}-${index}`, category: `Base-${token}`, unitPrice: String(quantity), lowStockThreshold: 100 } })).json();
    ids.push(product.id); await request.post(`/api/products/${product.id}/movements`, { data: { type: 'StockIn', quantity } });
  }
  await page.goto('/'); await page.getByLabel('Search by name or SKU').fill(token);
  await page.getByRole('button', { name: 'Filter Status', exact: true }).click();
  await page.getByRole('checkbox', { name: 'Low Stock', exact: true }).check(); await page.keyboard.press('Escape');
  await header(page, 'Stock').click(); await expectRows(page, ids);
  await page.getByRole('button', { name: `View ${token} A`, exact: true }).click();
  const details = page.getByRole('region', { name: 'Product details' });
  await details.getByRole('button', { name: 'Stock In', exact: true }).click();
  await details.getByLabel('Quantity', { exact: true }).fill('20'); await details.getByRole('button', { name: 'Post Stock In' }).click();
  await expectRows(page, [ids[1], ids[0], ids[2]]);
  await expect(header(page, 'Stock')).toHaveAttribute('aria-sort', 'ascending');
  await expect(page.getByRole('button', { name: 'Filter Status', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await details.getByRole('button', { name: 'Stock Out', exact: true }).click();
  await details.getByLabel('Quantity', { exact: true }).fill('21'); await details.getByRole('button', { name: 'Post Stock Out' }).click();
  await expectRows(page, ids);
  await header(page, 'Product').click();
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Name/).fill(`${token} Z`); await details.getByRole('button', { name: 'Save product' }).click();
  await expectRows(page, [ids[1], ids[2], ids[0]]);
  await header(page, 'Price').click(); await expectRows(page, ids);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Unit price/).fill('50'); await details.getByRole('button', { name: 'Save product' }).click();
  await expectRows(page, [ids[1], ids[0], ids[2]]);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Unit price/).fill('10'); await details.getByRole('button', { name: 'Save product' }).click();
  await expectRows(page, ids);
  await header(page, 'Price').click(); await expectRows(page, [ids[2], ids[0], ids[1]]);
  await header(page, 'Status').click(); await expectRows(page, ids);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Low-stock threshold/).fill('0'); await details.getByRole('button', { name: 'Save product' }).click();
  await expectRows(page, [ids[1], ids[2]]);
  await expect(header(page, 'Status')).toHaveAttribute('aria-sort', 'ascending');
  await page.getByRole('button', { name: 'Clear Status filter', exact: true }).click();
  await expectRows(page, [ids[1], ids[2], ids[0]]);
  await details.getByRole('button', { name: 'Stock Out', exact: true }).click();
  await details.getByLabel('Quantity', { exact: true }).fill('1'); await details.getByRole('button', { name: 'Post Stock Out' }).click();
  await expectRows(page, ids);
  await expect(header(page, 'Status')).toHaveAttribute('aria-sort', 'ascending');
  await expect(page.getByLabel('Search by name or SKU')).toHaveValue(token);
  await header(page, 'Category').click(); await expectRows(page, ids);
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Category/).fill(`ZZZ-${token}`); await details.getByRole('button', { name: 'Save product' }).click();
  await expectRows(page, [ids[1], ids[2], ids[0]]);
  await expect(header(page, 'Category')).toHaveAttribute('aria-sort', 'ascending');
  await header(page, 'Category').click(); await expectRows(page, ids);
  await header(page, 'Category').click(); await expect(header(page, 'Category')).toHaveAttribute('aria-sort', 'none');
  await expectRows(page, ids);
});
