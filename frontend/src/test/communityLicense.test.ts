import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';

it('uses matching MIT Community packages without Enterprise dependencies and ships their notice', () => {
  const root = process.cwd();
  const read = (path: string) => JSON.parse(readFileSync(resolve(root, path), 'utf8'));
  const community = read('node_modules/ag-grid-community/package.json');
  const react = read('node_modules/ag-grid-react/package.json');
  expect(community.version).toBe(react.version);
  expect(community.license).toBe('MIT'); expect(react.license).toBe('MIT');
  const lock = read('package-lock.json');
  expect(Object.keys(lock.packages).some(name => /(?:ag-grid-enterprise|@ag-grid-enterprise)/.test(name))).toBe(false);
  const readLicense = (path: string) => readFileSync(resolve(root, path), 'utf8').replace(/\r\n/g, '\n');
  const notice = readLicense('public/THIRD_PARTY_NOTICES.txt');
  expect(notice).toContain(readLicense('node_modules/ag-grid-community/LICENSE.txt').trim());
  expect(notice).toContain(readLicense('node_modules/ag-grid-react/LICENSE.txt').trim());
  for (const dependency of ['react', 'react-dom', 'scheduler'])
    expect(notice).toContain(readLicense(`node_modules/${dependency}/LICENSE`).trim());
});
