import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './e2e-demo',
  outputDir: './test-results/demo',
  workers: 1,
  fullyParallel: false,
  retries: 0,
  globalSetup: './e2e-support/global-setup.ts',
  metadata: { databaseSuite: 'demo' },
  use: { ...devices['Desktop Chrome'], baseURL: 'http://127.0.0.1:5173', trace: 'retain-on-failure' },
  webServer: [
    { command: 'npm run dev', url: 'http://127.0.0.1:5173', reuseExistingServer: false, timeout: 30000 },
  ],
});
