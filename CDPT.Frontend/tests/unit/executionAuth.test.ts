import assert from 'node:assert/strict';
import test from 'node:test';
import {
  clearExecutionAccess,
  getExecutionAccessToken,
  notifyExecutionUnauthorized,
  restoreExecutionAccess,
  setExecutionUnauthorizedHandler,
  setLocalExecutionAccessToken,
  storeExecutionAccess
} from '../../src/services/executionAuth.ts';

const values = new Map<string, string>();
const fakeStorage = {
  get length() { return values.size; },
  clear: () => values.clear(),
  getItem: (key: string) => values.get(key) ?? null,
  key: (index: number) => [...values.keys()][index] ?? null,
  removeItem: (key: string) => { values.delete(key); },
  setItem: (key: string, value: string) => { values.set(key, value); }
};
Object.defineProperty(globalThis, 'sessionStorage', { configurable: true, value: fakeStorage });

test('remote access stores its JWT per tab and restores it before expiry', () => {
  clearExecutionAccess();
  storeExecutionAccess({
    token: 'signed.jwt.token',
    username: 'operator',
    expiresAt: new Date(Date.now() + 60_000).toISOString()
  });
  assert.equal(getExecutionAccessToken(), 'signed.jwt.token');
  const saved = fakeStorage.getItem('cdpt.execution.access.v1');
  assert.ok(saved);

  clearExecutionAccess();
  assert.equal(getExecutionAccessToken(), '');
  assert.equal(fakeStorage.getItem('cdpt.execution.access.v1'), null);
  // Simulate a page reload restoring only what the tab still has stored.
  fakeStorage.setItem('cdpt.execution.access.v1', saved);
  assert.equal(restoreExecutionAccess(), true);
  assert.equal(getExecutionAccessToken(), 'signed.jwt.token');
});

test('expired or malformed stored access is discarded', () => {
  clearExecutionAccess();
  storeExecutionAccess({
    token: 'expired.jwt.token',
    username: 'operator',
    expiresAt: new Date(Date.now() - 1000).toISOString()
  });
  assert.equal(restoreExecutionAccess(), false);
  assert.equal(getExecutionAccessToken(), '');
  assert.equal(fakeStorage.getItem('cdpt.execution.access.v1'), null);

  fakeStorage.setItem('cdpt.execution.access.v1', '{broken');
  assert.equal(restoreExecutionAccess(), false);
  assert.equal(fakeStorage.getItem('cdpt.execution.access.v1'), null);
});

test('local capability stays in memory only and clears on logout', () => {
  clearExecutionAccess();
  setLocalExecutionAccessToken('local-capability');
  assert.equal(getExecutionAccessToken(), 'local-capability');
  assert.equal(fakeStorage.getItem('cdpt.execution.access.v1'), null);
  clearExecutionAccess();
  assert.equal(getExecutionAccessToken(), '');
});

test('an unauthorized response clears the token and notifies the store', () => {
  clearExecutionAccess();
  storeExecutionAccess({
    token: 'revoked.jwt.token',
    username: 'operator',
    expiresAt: new Date(Date.now() + 60_000).toISOString()
  });
  let calls = 0;
  setExecutionUnauthorizedHandler(() => { calls += 1; });
  notifyExecutionUnauthorized();
  assert.equal(calls, 1);
  assert.equal(getExecutionAccessToken(), '');
  setExecutionUnauthorizedHandler(null);
});
