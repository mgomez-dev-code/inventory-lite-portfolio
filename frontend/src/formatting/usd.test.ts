import { expect, it } from 'vitest';
import { formatUsdCents } from './usd';

it.each([
  [0, '$0.00'], [1, '$0.01'], [10, '$0.10'], [125, '$1.25'],
  [100005, '$1,000.05'], [9007199254740989, '$90,071,992,547,409.89'],
  [9007199254740990, '$90,071,992,547,409.90'], [9007199254740991, '$90,071,992,547,409.91'],
] as const)('formats %s integer cents exactly as %s', (cents, expected) => {
  expect(formatUsdCents(cents)).toBe(expected);
});
