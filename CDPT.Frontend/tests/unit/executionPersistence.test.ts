import assert from 'node:assert/strict';
import test from 'node:test';
import {
  EXECUTION_RUNTIME_STORAGE_KEY,
  clearExecutionState,
  loadExecutionState,
  parseExecutionState,
  saveExecutionState,
  type ExecutionStateStorage,
  type PersistedExecutionState
} from '../../src/utils/executionPersistence.ts';

const display = {
  serialNumber: 'SN-001',
  productCode: 'PRODUCT-A',
  planId: 'plan-1',
  planName: 'Demo plan',
  profileId: 'demo-live',
  profileName: 'Demo Live',
  totalTestCases: 4
};

const request = {
  dutLookupId: 'lookup-001',
  serialNumber: display.serialNumber,
  productCode: display.productCode,
  showLogs: true,
  logLevel: 'Information',
  idempotencyKey: 'execution-0123456789abcdef'
};

const snapshot = {
  schemaVersion: '1.0',
  snapshotId: 'snapshot-001',
  serialNumber: display.serialNumber,
  productCode: display.productCode,
  source: 'mes.collection',
  upstreamRevision: 'rev-42',
  retrievedAt: '2026-12-30T00:00:00Z',
  attributes: {
    model: 'CDPT-X1',
    firmwareVersion: '1.2.3',
    flags: { hiPot: true },
    channels: [1, 2, 3]
  }
};

const pendingState: PersistedExecutionState = {
  version: 1,
  sessionId: 'session-1',
  selectedProfileId: display.profileId,
  selectedPlanId: display.planId,
  pendingStart: { request, display, selectionReady: true, snapshot },
  run: null
};

function memoryStorage(initial?: string): ExecutionStateStorage & { values: Map<string, string> } {
  const values = new Map<string, string>();
  if (initial !== undefined) values.set(EXECUTION_RUNTIME_STORAGE_KEY, initial);
  return {
    values,
    getItem: key => values.get(key) ?? null,
    setItem: (key, value) => { values.set(key, value); },
    removeItem: key => { values.delete(key); }
  };
}

test('persists and restores a confirmed pending start together with its exact retry payload', () => {
  const storage = memoryStorage();
  assert.equal(saveExecutionState(pendingState, storage), true);
  assert.deepEqual(loadExecutionState(storage), pendingState);
  assert.equal(storage.values.has(EXECUTION_RUNTIME_STORAGE_KEY), true);

  const restored = loadExecutionState(storage)!;
  assert.equal(restored.pendingStart!.request.dutLookupId, 'lookup-001');
  assert.deepEqual(restored.pendingStart!.request, request);
  assert.deepEqual(restored.pendingStart!.snapshot, snapshot);
  assert.equal(Object.hasOwn(restored.pendingStart!.request, 'lotNo'), false);
  assert.equal(Object.hasOwn(restored.pendingStart!.request, 'comment'), false);
  // A second reload (the resume-after-retry path) must still carry the exact same lookup/payload.
  const storageAfterRetry = memoryStorage(JSON.stringify(restored));
  assert.deepEqual(loadExecutionState(storageAfterRetry), pendingState);

  clearExecutionState(storage);
  assert.equal(loadExecutionState(storage), null);
});

test('legacy extra run-context fields on a pending request are ignored, never replayed', () => {
  const legacy = {
    ...pendingState,
    pendingStart: {
      ...pendingState.pendingStart!,
      request: {
        ...request,
        operatingMode: 'Production',
        stationType: 'Final',
        testerId: 'Tester-01',
        lastCycleResult: true,
        slotId: 'slot-1'
      }
    }
  };
  assert.deepEqual(parseExecutionState(JSON.stringify(legacy)), pendingState);
});

test('an old pending request without dutLookupId is rejected instead of being resumed or silently migrated', () => {
  const withoutLookup = {
    ...pendingState,
    pendingStart: {
      ...pendingState.pendingStart!,
      request: {
        serialNumber: display.serialNumber,
        productCode: display.productCode,
        lotNo: 'LOT-7',
        comment: 'old request',
        showLogs: true,
        logLevel: 'Information',
        idempotencyKey: 'execution-0123456789abcdef'
      }
    }
  };
  assert.equal(parseExecutionState(JSON.stringify(withoutLookup)), null);
});

test('persists a runtime run and ignores empty/malformed/stale storage', () => {
  const runState: PersistedExecutionState = {
    ...pendingState,
    pendingStart: null,
    run: { runId: 'run-1', sessionId: 'session-1', startedAt: '2026-12-18T00:00:00Z', display, snapshot }
  };
  assert.deepEqual(parseExecutionState(JSON.stringify(runState)), runState);
  const runWithoutPreview: PersistedExecutionState = {
    ...pendingState,
    pendingStart: null,
    run: { runId: 'run-2', sessionId: 'session-1', startedAt: '2026-12-18T00:00:00Z', display }
  };
  assert.deepEqual(parseExecutionState(JSON.stringify(runWithoutPreview)), runWithoutPreview);
  for (const raw of [null, '', '{bad', 'null', '[]', JSON.stringify({ ...pendingState, version: 2 }), JSON.stringify({ ...pendingState, selectedProfileId: 7 })]) {
    assert.equal(parseExecutionState(raw), null);
  }
});

test('a pending request may omit the identity echo while still requiring the lookup id', () => {
  const { serialNumber: _serial, productCode: _product, ...withoutEcho } = request;
  const state = {
    ...pendingState,
    pendingStart: { ...pendingState.pendingStart!, request: withoutEcho }
  };
  const parsed = parseExecutionState(JSON.stringify(state));
  assert.deepEqual(parsed?.pendingStart?.request, withoutEcho);
});

test('a malformed snapshot preview is dropped without losing the durable pending start', () => {
  const malformed = {
    ...pendingState,
    pendingStart: {
      ...pendingState.pendingStart!,
      snapshot: { ...snapshot, attributes: 'not-an-object' }
    }
  };
  const parsed = parseExecutionState(JSON.stringify(malformed));
  assert.ok(parsed);
  assert.equal(parsed!.pendingStart!.request.dutLookupId, request.dutLookupId);
  assert.deepEqual(parsed!.pendingStart!.request, request);
  assert.equal(parsed!.pendingStart!.snapshot, undefined);
});

test('a snapshot preview with mismatched identity is rejected', () => {
  const mismatched = {
    ...pendingState,
    pendingStart: {
      ...pendingState.pendingStart!,
      snapshot: { ...snapshot, serialNumber: 'OTHER' }
    }
  };
  assert.equal(parseExecutionState(JSON.stringify(mismatched)), null);
});

test('round-trips a page owner token while older records without one remain readable', () => {
  const owned: PersistedExecutionState = { ...pendingState, ownerToken: 'owner-secret-token' };
  assert.deepEqual(parseExecutionState(JSON.stringify(owned)), owned);
  assert.deepEqual(parseExecutionState(JSON.stringify(pendingState)), pendingState);
  assert.equal(parseExecutionState(JSON.stringify({ ...pendingState, ownerToken: 42 })), null);
  assert.equal(loadExecutionState(memoryStorage()), null);
  const storage = memoryStorage();
  saveExecutionState(owned, storage);
  assert.deepEqual(loadExecutionState(storage), owned);
});

test('keeps an owned session with no selected plan or run recoverable', () => {
  const fresh: PersistedExecutionState = {
    version: 1,
    sessionId: 'session-fresh',
    ownerToken: 'owner-secret-token',
    selectedProfileId: '',
    selectedPlanId: null,
    pendingStart: null,
    run: null
  };
  const storage = memoryStorage();
  assert.equal(saveExecutionState(fresh, storage), true);
  assert.deepEqual(parseExecutionState(storage.values.get(EXECUTION_RUNTIME_STORAGE_KEY) ?? null), fresh);
  assert.deepEqual(loadExecutionState(storage), fresh);
});

test('rejects inconsistent or unsafe recovery records instead of guessing', () => {
  const cases = [
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, request: { ...request, dutLookupId: '   ' } } },
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, request: { ...request, dutLookupId: 7 } } },
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, request: { ...request, idempotencyKey: '   ' } } },
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, request: { ...request, serialNumber: 'OTHER' } } },
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, request: { ...request, productCode: 'OTHER' } } },
    { ...pendingState, selectedPlanId: 7 },
    { ...pendingState, pendingStart: { ...pendingState.pendingStart!, selectionReady: 'yes' } },
    { ...pendingState, run: { runId: 'run-1', sessionId: 'session-1', startedAt: '2026-12-18T00:00:00Z', display } },
    { ...pendingState, run: { runId: 'run-1', sessionId: 'another-session', startedAt: '2026-12-18T00:00:00Z', display } }
  ];
  for (const value of cases) assert.equal(parseExecutionState(JSON.stringify(value)), null);
});

test('storage failures never break a live execution session', () => {
  const unavailable: ExecutionStateStorage = {
    getItem() { throw new Error('storage disabled'); },
    setItem() { throw new Error('quota exceeded'); },
    removeItem() { throw new Error('storage disabled'); }
  };
  assert.equal(loadExecutionState(unavailable), null);
  assert.equal(saveExecutionState(pendingState, unavailable), false);
  assert.doesNotThrow(() => clearExecutionState(unavailable));
  assert.equal(loadExecutionState(null), null);
  assert.equal(saveExecutionState(pendingState, null), false);
  assert.doesNotThrow(() => clearExecutionState(null));
});
