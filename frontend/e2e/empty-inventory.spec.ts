import { expect, test } from '@playwright/test';

test('fresh migrated database serves persisted zero cards and the empty catalog', async ({ page, request }) => {
  // The creation journey uses the same run-owned database after this regression check.
  const response = await request.get('/api/inventory');
  expect(response.ok()).toBeTruthy();
  expect(await response.json()).toEqual({ products: [], summary: {
    totalProducts: 0, lowStockProducts: 0, outOfStockProducts: 0, distinctCategories: 0,
  } });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Inventory overview' })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Inventory summary' }).getByText('0', { exact: true })).toHaveCount(4);
  await expect(page.getByRole('heading', { name: 'Your inventory starts here' })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveCount(0);
  await page.setViewportSize({ width: 375, height: 812 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBeTruthy();
});
