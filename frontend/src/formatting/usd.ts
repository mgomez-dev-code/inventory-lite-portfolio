const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });

// Prices arrive as exact, non-negative safe-integer cents. Keep the dollar amount
// integral too: dividing a Number by 100 loses cents near the accepted upper bound.
export function formatUsdCents(cents: number): string {
  const amount = BigInt(cents);
  const fraction = String(amount % 100n).padStart(2, '0');
  return usd.formatToParts(amount / 100n)
    .map(part => part.type === 'fraction' ? fraction : part.value).join('');
}
