import { describe, expect, it } from 'vitest';
import { matchesProductSearch } from './search';

describe('global name/SKU search', () => {
  const product = { name: 'Blue Pen', sku: 'OFF-123' };
  it.each(['', ' ', 'blue', 'PEN', 'off-', '123', ' Blue Pen '])('matches %j', query => {
    expect(matchesProductSearch(product, query)).toBe(true);
  });
  it.each(['Office', 'Blue 123', 'none'])('does not match %j', query => {
    expect(matchesProductSearch(product, query)).toBe(false);
  });
});
