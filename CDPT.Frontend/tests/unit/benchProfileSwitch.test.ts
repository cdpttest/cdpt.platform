import test from 'node:test';
import assert from 'node:assert/strict';
import {
  canSwitchBenchProfile,
  switchBenchProfile,
  type BenchProfileSwitchDeps,
  type BenchProfileSwitchState
} from '../../src/utils/benchProfileSwitch.ts';
import type { SettingsOverviewDto } from '../../src/types/settings.ts';

const idle: BenchProfileSwitchState = {
  sessionId: 'session-1',
  currentProfile: 'demo-live',
  targetProfile: 'production',
  busy: false,
  debugActive: false,
  hasPlan: false
};

function overview(currentProfile: string): SettingsOverviewDto {
  return { currentProfile, profiles: [], components: [] };
}

test('a profile change is offered only without an open plan, busy work or active Debug', () => {
  assert.equal(canSwitchBenchProfile(idle), true);
  for (const change of [
    { hasPlan: true },
    { busy: true },
    { debugActive: true },
    { sessionId: '  ' },
    { targetProfile: '' },
    { targetProfile: 'demo-live' }
  ]) {
    assert.equal(canSwitchBenchProfile({ ...idle, ...change }), false, JSON.stringify(change));
  }
});

test('a disallowed profile change never calls either backend endpoint', async () => {
  const calls: string[] = [];
  const deps: BenchProfileSwitchDeps = {
    selectSessionProfile: async (_session, name) => { calls.push(`runner:${name}`); },
    selectBenchProfile: async (name) => { calls.push(`bench:${name}`); return overview(name); },
    getSettingsOverview: async () => { calls.push('overview'); return overview('demo-live'); }
  };
  const result = await switchBenchProfile({ ...idle, hasPlan: true }, deps);
  assert.deepEqual(result, { ok: false });
  assert.deepEqual(calls, []);
});

test('a successful change binds the runner then the Bench setting and returns its authoritative overview', async () => {
  const calls: string[] = [];
  const selected = overview('production');
  const deps: BenchProfileSwitchDeps = {
    selectSessionProfile: async (session, name) => { calls.push(`runner:${session}:${name}`); },
    selectBenchProfile: async (name) => { calls.push(`bench:${name}`); return selected; },
    getSettingsOverview: async () => { calls.push('overview'); return overview('unexpected'); }
  };
  const result = await switchBenchProfile(idle, deps);
  assert.deepEqual(result, { ok: true, overview: selected });
  assert.deepEqual(calls, ['runner:session-1:production', 'bench:production']);
});

test('a failed runner change restores the old runner profile and never changes the global profile', async () => {
  const calls: string[] = [];
  const failure = new Error('runner switch failed');
  const deps: BenchProfileSwitchDeps = {
    selectSessionProfile: async (_session, name) => {
      calls.push(`runner:${name}`);
      if (name === 'production') throw failure;
    },
    selectBenchProfile: async (name) => { calls.push(`bench:${name}`); return overview(name); },
    getSettingsOverview: async () => { calls.push('overview'); return overview('demo-live'); }
  };
  const result = await switchBenchProfile(idle, deps);
  assert.equal(result.ok, false);
  assert.equal(result.error, failure);
  assert.deepEqual(result.rollbackErrors, []);
  assert.deepEqual(calls, ['runner:production', 'runner:demo-live', 'overview']);
  assert.equal(result.overview?.currentProfile, 'demo-live');
});

test('a failed global change rolls both profiles back and reports the restored overview', async () => {
  const calls: string[] = [];
  const failure = new Error('bench switch failed');
  const restored = overview('demo-live');
  const deps: BenchProfileSwitchDeps = {
    selectSessionProfile: async (_session, name) => { calls.push(`runner:${name}`); },
    selectBenchProfile: async (name) => {
      calls.push(`bench:${name}`);
      if (name === 'production') throw failure;
      return overview(name);
    },
    getSettingsOverview: async () => { calls.push('overview'); return restored; }
  };
  const result = await switchBenchProfile(idle, deps);
  assert.equal(result.ok, false);
  assert.equal(result.error, failure);
  assert.deepEqual(result.rollbackErrors, []);
  assert.equal(result.overview, restored);
  assert.deepEqual(calls, ['runner:production', 'bench:production', 'runner:demo-live', 'bench:demo-live', 'overview']);
});

test('rollback and refresh failures are returned without hiding the original error', async () => {
  const calls: string[] = [];
  const original = new Error('bench switch failed');
  const runnerRollback = new Error('runner rollback failed');
  const benchRollback = new Error('bench rollback failed');
  const refresh = new Error('overview refresh failed');
  const deps: BenchProfileSwitchDeps = {
    selectSessionProfile: async (_session, name) => {
      calls.push(`runner:${name}`);
      if (name === 'demo-live') throw runnerRollback;
    },
    selectBenchProfile: async (name) => {
      calls.push(`bench:${name}`);
      if (name === 'production') throw original;
      throw benchRollback;
    },
    getSettingsOverview: async () => { calls.push('overview'); throw refresh; }
  };
  const result = await switchBenchProfile(idle, deps);
  assert.equal(result.ok, false);
  assert.equal(result.error, original);
  assert.deepEqual(result.rollbackErrors, [runnerRollback, benchRollback, refresh]);
  assert.equal(result.overview, undefined);
  assert.deepEqual(calls, ['runner:production', 'bench:production', 'runner:demo-live', 'bench:demo-live', 'overview']);
});
