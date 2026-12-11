import type { FullConfig } from '@playwright/test';

export default function requireIsolatedPostgres(config: FullConfig) {
  if (process.env.INVENTORY_BROWSER_SUITE !== config.metadata.databaseSuite) {
    throw new Error('Run npm run test:e2e or npm run test:demo so the PostgreSQL runner owns database and server cleanup.');
  }
}
