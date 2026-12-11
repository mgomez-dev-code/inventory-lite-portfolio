export interface ProductDraft {
  name: string;
  sku: string;
  category: string;
  unitPrice: string;
  lowStockThreshold: string;
  description: string;
}

export type ProductErrors = Partial<Record<keyof ProductDraft, string>>;

export function validateProduct(draft: ProductDraft): ProductErrors {
  const errors: ProductErrors = {};
  for (const field of ['name', 'sku', 'category'] as const)
    if (!draft[field].trim()) errors[field] = `${field === 'sku' ? 'SKU' : field[0].toUpperCase() + field.slice(1)} is required.`;
  const priceText = draft.unitPrice.trim();
  const priceFormatValid = /^\d+(?:\.\d{1,2})?$/.test(priceText);
  const [whole, fraction = ''] = priceText.split('.');
  if (!priceFormatValid || BigInt(whole) * 100n + BigInt(fraction.padEnd(2, '0')) > 9007199254740991n)
    errors.unitPrice = 'Enter a non-negative USD price with at most two decimal places.';
  if (!/^\d+$/.test(draft.lowStockThreshold.trim()) || Number(draft.lowStockThreshold) > 2147483647)
    errors.lowStockThreshold = 'Enter a non-negative whole number up to 2147483647.';
  return errors;
}
