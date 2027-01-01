import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildStartRunPayload,
  formatDutAttribute,
  parseDutContextSnapshot,
  parseDutInfoLookupResponse,
  SUPPORTED_DUT_SCHEMA_VERSION
} from '../../src/utils/dutInfo.ts';

const identity = { serialNumber: 'SN-001', productCode: 'PRODUCT-A' };

function lookupResponse(overrides: Record<string, unknown> = {}) {
  return {
    lookupId: 'lookup-001',
    expiresAt: '2026-12-30T01:00:00Z',
    snapshot: {
      schemaVersion: '1.0',
      snapshotId: 'snapshot-001',
      serialNumber: 'SN-001',
      productCode: 'PRODUCT-A',
      source: 'mes.collection',
      upstreamRevision: 'rev-42',
      retrievedAt: '2026-12-30T00:00:00Z',
      attributes: {
        model: 'CDPT-X1',
        firmwareVersion: '1.2.3',
        ratedVoltage: 230.5,
        hiPotEnabled: true,
        flags: { safetyClass: 'I' },
        channels: [1, 2, 3],
        note: null
      }
    },
    ...overrides
  };
}

test('lookup success parses the response and preserves typed attributes', () => {
  const parsed = parseDutInfoLookupResponse(lookupResponse(), identity);
  assert.equal(SUPPORTED_DUT_SCHEMA_VERSION, '1.0');
  assert.equal(parsed.lookupId, 'lookup-001');
  assert.equal(parsed.expiresAt, '2026-12-30T01:00:00Z');
  assert.deepEqual(parsed.snapshot, {
    schemaVersion: '1.0',
    snapshotId: 'snapshot-001',
    serialNumber: 'SN-001',
    productCode: 'PRODUCT-A',
    source: 'mes.collection',
    upstreamRevision: 'rev-42',
    retrievedAt: '2026-12-30T00:00:00Z',
    attributes: {
      model: 'CDPT-X1',
      firmwareVersion: '1.2.3',
      ratedVoltage: 230.5,
      hiPotEnabled: true,
      flags: { safetyClass: 'I' },
      channels: [1, 2, 3],
      note: null
    }
  });
  assert.equal(typeof parsed.snapshot.attributes.ratedVoltage, 'number');
  assert.equal(typeof parsed.snapshot.attributes.hiPotEnabled, 'boolean');
  assert.deepEqual(parsed.snapshot.attributes.flags, { safetyClass: 'I' });
  assert.deepEqual(parsed.snapshot.attributes.channels, [1, 2, 3]);
});

test('lookup success trims identity fields and tolerates an absent revision or empty attributes', () => {
  const parsed = parseDutInfoLookupResponse({
    lookupId: ' lookup-002 ',
    expiresAt: '2026-12-30T01:00:00Z',
    snapshot: {
      schemaVersion: '1.0',
      snapshotId: ' snapshot-002 ',
      serialNumber: ' SN-001 ',
      productCode: ' PRODUCT-A ',
      source: ' manual ',
      retrievedAt: '2026-12-30T00:00:00Z'
    }
  }, { serialNumber: '  SN-001  ', productCode: ' PRODUCT-A ' });
  assert.equal(parsed.lookupId, 'lookup-002');
  assert.equal(parsed.snapshot.serialNumber, 'SN-001');
  assert.equal(parsed.snapshot.productCode, 'PRODUCT-A');
  assert.equal(parsed.snapshot.source, 'manual');
  assert.equal(parsed.snapshot.upstreamRevision, null);
  assert.deepEqual(parsed.snapshot.attributes, {});
});

test('lookup failure rejects malformed bodies, unsupported schema versions and identity mismatches', () => {
  const badBodies: unknown[] = [
    null,
    'text',
    [],
    lookupResponse({ lookupId: '' }),
    lookupResponse({ lookupId: '   ' }),
    lookupResponse({ lookupId: 7 }),
    lookupResponse({ expiresAt: 'not-a-timestamp' }),
    lookupResponse({ expiresAt: '' }),
    lookupResponse({ snapshot: null }),
    lookupResponse({ snapshot: [] })
  ];
  for (const body of badBodies) {
    assert.throws(() => parseDutInfoLookupResponse(body), /Invalid DUT information response/);
  }

  const base = lookupResponse();
  const badSnapshots: Array<Record<string, unknown>> = [
    { ...base.snapshot, schemaVersion: '2.0' },
    { ...base.snapshot, schemaVersion: undefined },
    { ...base.snapshot, snapshotId: '' },
    { ...base.snapshot, serialNumber: '' },
    { ...base.snapshot, productCode: '   ' },
    { ...base.snapshot, source: '' },
    { ...base.snapshot, retrievedAt: 'not-a-date' },
    { ...base.snapshot, upstreamRevision: 42 },
    { ...base.snapshot, attributes: [] },
    { ...base.snapshot, attributes: 'model=CDPT-X1' },
    { ...base.snapshot, attributes: 7 }
  ];
  for (const snapshot of badSnapshots) {
    assert.throws(() => parseDutInfoLookupResponse({ ...base, snapshot }));
  }
  assert.throws(
    () => parseDutInfoLookupResponse(base, { serialNumber: 'SN-OTHER', productCode: 'PRODUCT-A' }),
    /identity does not match/
  );
  assert.throws(
    () => parseDutInfoLookupResponse(base, { serialNumber: 'SN-001', productCode: 'PRODUCT-B' }),
    /identity does not match/
  );
  assert.throws(
    () => parseDutContextSnapshot({ ...base.snapshot, schemaVersion: '9' }, identity),
    /Unsupported DUT information schema version: 9/
  );
});

test('start payload carries dutLookupId plus runtime settings and never legacy fields', () => {
  const lookup = parseDutInfoLookupResponse(lookupResponse(), identity);
  const payload = buildStartRunPayload(lookup, { showLogs: true, logLevel: 'Information' }, 'execution-key-001');
  assert.deepEqual(payload, {
    dutLookupId: 'lookup-001',
    serialNumber: 'SN-001',
    productCode: 'PRODUCT-A',
    showLogs: true,
    logLevel: 'Information',
    idempotencyKey: 'execution-key-001'
  });
  assert.deepEqual(Object.keys(payload).sort(), [
    'dutLookupId',
    'idempotencyKey',
    'logLevel',
    'productCode',
    'serialNumber',
    'showLogs'
  ]);
  for (const legacy of ['lotNo', 'comment', 'operatingMode', 'stationType', 'testerId', 'lastCycleResult', 'slotId']) {
    assert.equal(Object.hasOwn(payload, legacy), false);
  }
  assert.equal(JSON.stringify(payload).includes('lotNo'), false);

  const other = buildStartRunPayload(lookup, { showLogs: false, logLevel: 'Error' }, 'execution-key-002');
  assert.equal(other.showLogs, false);
  assert.equal(other.logLevel, 'Error');
  assert.equal(other.dutLookupId, 'lookup-001');
});

test('building a start payload refuses a missing lookup, blank lookup id or blank idempotency key', () => {
  const lookup = parseDutInfoLookupResponse(lookupResponse(), identity);
  const settings = { showLogs: true, logLevel: 'Information' };
  assert.throws(() => buildStartRunPayload({ ...lookup, lookupId: '  ' }, settings, 'key'), /lookup is required/);
  assert.throws(() => buildStartRunPayload({ ...lookup, snapshot: undefined as never }, settings, 'key'), /lookup is required/);
  assert.throws(() => buildStartRunPayload(undefined as never, settings, 'key'), /lookup is required/);
  assert.throws(() => buildStartRunPayload(lookup, settings, '   '), /idempotency key is required/);
});

test('attribute formatting renders primitives and nested JSON generically', () => {
  assert.equal(formatDutAttribute('CDPT-X1'), 'CDPT-X1');
  assert.equal(formatDutAttribute(''), '');
  assert.equal(formatDutAttribute(230.5), '230.5');
  assert.equal(formatDutAttribute(true), 'true');
  assert.equal(formatDutAttribute(null), 'null');
  assert.equal(formatDutAttribute(undefined), 'null');
  assert.equal(formatDutAttribute({ safetyClass: 'I', channels: [1, 2] }), '{"safetyClass":"I","channels":[1,2]}');
  assert.equal(formatDutAttribute([1, 'two', false]), '[1,"two",false]');
});
