import { describe, expect, it } from 'vitest';
import { validateProduct, type ProductDraft } from './productValidation';

const valid: ProductDraft = { name: 'Pen', sku: 'A', category: 'Office', unitPrice: '0', lowStockThreshold: '0', description: '' };
describe('product input', () => {
  it('allows zero values and an empty optional description', () => expect(validateProduct(valid)).toEqual({}));
  it.each(['', '-1', '1.001', '1.000', '1e2', 'NaN', '1,20', '90071992547409.92'])('rejects price %j', value => {
    expect(validateProduct({ ...valid, unitPrice: value })).toHaveProperty('unitPrice');
  });
  it.each(['', '-1', '1.5', '2147483648'])('rejects threshold %j', value => {
    expect(validateProduct({ ...valid, lowStockThreshold: value })).toHaveProperty('lowStockThreshold');
  });
  it('rejects whitespace required fields', () => {
    expect(Object.keys(validateProduct({ ...valid, name: ' ', sku: ' ', category: ' ' }))).toEqual(['name', 'sku', 'category']);
  });
});
