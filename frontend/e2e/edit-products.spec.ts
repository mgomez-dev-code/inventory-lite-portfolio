import { expect, test } from '@playwright/test';

test('QA-UX-001: create and edit reject invalid typing/paste while allowing price replacement', async ({ page, context, request }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  const name = `Price input ${Date.now()}`;
  await page.goto('/');
  await page.getByRole('button', { name: 'Add Product', exact: true }).click();
  await page.getByLabel(/^Name/).fill(name);
  await page.getByLabel(/^SKU/).fill(name);
  await page.getByLabel(/^Category/).fill('QA prices');
  await page.getByLabel(/^Low-stock threshold/).fill('5');

  for (const [mode, replacement] of [['create', '3.50'], ['edit', '4.25']]) {
    if (mode === 'edit') {
      await page.getByRole('button', { name: `View ${name}`, exact: true }).click();
      await page.getByRole('button', { name: 'Edit product', exact: true }).click();
    }
    const price = page.getByLabel(/^Unit price/);
    await price.fill('');
    await price.pressSequentially('12a.345');
    await expect(price).toHaveValue('12.34');
    await price.press('ControlOrMeta+A');
    await page.evaluate(() => navigator.clipboard.writeText('1a.25'));
    await price.press('ControlOrMeta+V');
    await expect(price).toHaveValue('12.34');
    await page.evaluate(value => navigator.clipboard.writeText(value), replacement);
    await price.press('ControlOrMeta+V');
    await expect(price).toHaveValue(replacement);
    await page.getByRole('button', { name: 'Save product' }).click();
    await expect(page.getByRole('status').filter({ hasText: mode === 'create' ? 'Product saved.' : 'Product updated.' })).toBeVisible();
  }
  const inventory = await (await request.get('/api/inventory')).json();
  expect(inventory.products.find((product: { sku: string }) => product.sku === name).unitPriceCents).toBe(425);
});

test('view and edit persisted details while preserving identity, stock and search', async ({ page, request }) => {
  const baseline = await (await request.get('/api/inventory')).json();
  const suffix = Date.now();
  const first = await request.post('/api/products', { data: { name: 'Editing Pen', sku: `EDIT-${suffix}`, category: `Original-${suffix}`, unitPrice: '1.25', lowStockThreshold: 5, description: 'Original description' } });
  const product = await first.json();
  const second = await (await request.post('/api/products', { data: { name: 'Editing Pencil', sku: `SECOND-${suffix}`, category: `Original-${suffix}`, unitPrice: '0', lowStockThreshold: 0 } })).json();
  await page.goto('/');
  await page.getByLabel('Search by name or SKU').fill('Editing Pen');
  await page.getByRole('button', { name: 'View Editing Pen', exact: true }).click();
  const details = page.getByRole('region', { name: 'Product details' });
  await expect(details.getByText('Original description')).toBeVisible();
  await expect(details.getByText(`EDIT-${suffix}`)).toBeVisible();
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await expect(details.getByLabel(/^SKU/)).toHaveAttribute('readonly');
  await expect(page.getByRole('button', { name: 'Add Product', exact: true })).toBeDisabled();
  await details.getByLabel(/^Name/).fill(' ');
  await details.getByRole('button', { name: 'Save product' }).click();
  await expect(details.getByRole('alert')).toContainText('Check the highlighted');
  await details.getByLabel(/^Name/).fill('Renamed item');
  await details.getByLabel(/^Category/).fill(` tools-${suffix} `);
  await details.getByLabel(/^Unit price/).fill('2.50');
  await details.getByLabel(/^Low-stock threshold/).fill('0');
  await details.getByLabel('Description (optional)').fill('Updated description');
  await details.getByRole('button', { name: 'Save product' }).click();
  await expect(page.getByText('Product updated.', { exact: true })).toBeVisible();
  await expect(details.getByRole('heading', { name: 'Renamed item' })).toBeVisible();
  await expect(details.getByText('Updated description')).toBeVisible();
  await expect(details.getByText('Out of Stock', { exact: true })).toBeVisible();
  await expect(page.getByLabel('Search by name or SKU')).toHaveValue('Editing Pen');
  await expect(page.getByRole('button', { name: 'View Renamed item' })).toHaveCount(0);
  const categories = page.getByRole('heading', { name: 'Categories', exact: true }).locator('..').locator('.metric');
  await expect(categories).toHaveText(String(baseline.summary.distinctCategories + 2));
  const persisted = await (await request.get(`/api/products/${product.id}`)).json();
  expect(persisted).toMatchObject({ id: product.id, sku: product.sku, quantity: 0, name: 'Renamed item', categoryKey: `TOOLS-${suffix}`, unitPriceCents: 250, lowStockThreshold: 0 });

  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Name/).fill('Discard me');
  await details.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(details.getByRole('heading', { name: 'Renamed item' })).toBeVisible();
  await details.getByRole('button', { name: 'Close details' }).click();
  await page.getByRole('button', { name: 'Clear search' }).click();

  // A second edit uses a case variant of the same category; the global count merges them.
  await page.getByRole('button', { name: 'View Editing Pencil', exact: true }).click();
  await details.getByRole('button', { name: 'Edit product', exact: true }).click();
  await details.getByLabel(/^Category/).fill(`TOOLS-${suffix}`);
  await details.getByLabel('Description (optional)').fill('');
  await details.getByRole('button', { name: 'Save product' }).click();
  await expect(categories).toHaveText(String(baseline.summary.distinctCategories + 1));
  await expect(details.getByText('No description.')).toBeVisible();
  const reread = await (await request.get(`/api/products/${second.id}`)).json();
  expect(reread.sku).toBe(second.sku);
  await page.reload();
  await page.getByRole('button', { name: 'View Renamed item', exact: true }).click();
  await expect(details.getByText('Updated description')).toBeVisible();
  await page.setViewportSize({ width: 375, height: 812 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBeTruthy();
});
