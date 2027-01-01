import assert from 'node:assert/strict';
import test from 'node:test';
import { defaultRuntimeSettings, normalizeRuntimeSettings } from '../../src/utils/settingsPreferences.ts';

test('repeat-display preference defaults to off in a fresh browser', () => {
  assert.deepEqual(defaultRuntimeSettings(), {
    showLogs: true,
    showLastCycleOnly: false,
    logLevel: 'Information',
    defaultProfileId: undefined
  });
  assert.deepEqual(normalizeRuntimeSettings(null), defaultRuntimeSettings());
  assert.deepEqual(normalizeRuntimeSettings({}), defaultRuntimeSettings());
});

test('the legacy lastCycleResult preference migrates once to the neutral name', () => {
  assert.equal(normalizeRuntimeSettings({ lastCycleResult: true }).showLastCycleOnly, true);
  assert.equal(normalizeRuntimeSettings({ lastCycleResult: false }).showLastCycleOnly, false);
  assert.equal(normalizeRuntimeSettings({ showLastCycleOnly: false, lastCycleResult: true }).showLastCycleOnly, false);
  assert.equal(normalizeRuntimeSettings({ showLastCycleOnly: true, lastCycleResult: false }).showLastCycleOnly, true);
});

test('removed TestContext-derived and obsolete SettingsDialog fields are discarded', () => {
  assert.deepEqual(normalizeRuntimeSettings({
    operatingMode: 'Repair',
    stationType: 'Final',
    testerId: 'Tester-01',
    operation: 'Calibration',
    testContextParameters: [{ name: 'OperatingMode', value: 'Repair' }],
    profiles: [],
    instrument: 'InstDemo'
  }), defaultRuntimeSettings());
});

test('persisted preferences are normalized and unrelated invalid values fall back safely', () => {
  assert.deepEqual(normalizeRuntimeSettings({
    showLogs: false,
    showLastCycleOnly: true,
    logLevel: 'Warning',
    defaultProfileId: 'demo-live'
  }), {
    showLogs: false,
    showLastCycleOnly: true,
    logLevel: 'Warning',
    defaultProfileId: 'demo-live'
  });
  assert.deepEqual(normalizeRuntimeSettings({ showLogs: false, logLevel: 'verbose', defaultProfileId: 42 }), {
    showLogs: false,
    showLastCycleOnly: false,
    logLevel: 'Information',
    defaultProfileId: undefined
  });
});
