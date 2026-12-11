import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  outputDir: './test-results/regression',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  globalSetup: './e2e-support/global-setup.ts',
  metadata: { databaseSuite: 'regression' },
  use: { baseURL: 'http://127.0.0.1:5173', trace: 'retain-on-failure' },
  projects: [
    { name: 'chromium-foundation', testMatch: 'empty-inventory.spec.ts', use: { ...devices['Desktop Chrome'] } },
    { name: 'chromium-catalog', testMatch: 'create-products.spec.ts', dependencies: ['chromium-foundation'], use: { ...devices['Desktop Chrome'] } },
    { name: 'chromium-editing', testMatch: 'edit-products.spec.ts', dependencies: ['chromium-catalog'], use: { ...devices['Desktop Chrome'] } },
    { name: 'chromium-stock', testMatch: 'stock-movements.spec.ts', dependencies: ['chromium-editing'], use: { ...devices['Desktop Chrome'] } },
    { name: 'chromium-filters', testMatch: 'column-filters.spec.ts', dependencies: ['chromium-stock'], use: { ...devices['Desktop Chrome'] } },
    { name: 'chromium-sorting', testMatch: 'sorting.spec.ts', dependencies: ['chromium-filters'], use: { ...devices['Desktop Chrome'] } },
  ],
  webServer: [
    { command: 'npm run dev', url: 'http://127.0.0.1:5173', reuseExistingServer: false, timeout: 30000 },
  ],
});
